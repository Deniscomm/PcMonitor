use crate::domain::benchmark_policy::{
    calculate_score, calculate_value, count_different_rgba_pixels, BenchmarkMetric,
};
use std::panic::{catch_unwind, AssertUnwindSafe};

const INVALID_SCORE: i32 = i32::MIN;

#[no_mangle]
pub extern "C" fn pcmonitor_benchmark_policy_v1_value(
    metric: i32,
    amount: f64,
    elapsed_seconds: f64,
) -> f64 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        let metric = BenchmarkMetric::from_ffi_value(metric)?;
        calculate_value(metric, amount, elapsed_seconds)
    }));

    match result {
        Ok(Some(value)) => value,
        Ok(None) | Err(_) => f64::NAN,
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_benchmark_policy_v1_score(metric: i32, value: f64) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        let metric = BenchmarkMetric::from_ffi_value(metric)?;
        calculate_score(metric, value)
    }));

    match result {
        Ok(Some(score)) => score,
        Ok(None) | Err(_) => INVALID_SCORE,
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_benchmark_policy_v1_gpu_frame_rate_score(average_fps: f64) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        crate::domain::benchmark_policy::calculate_gpu_frame_rate_score(average_fps)
    }));

    match result {
        Ok(Some(score)) => score,
        Ok(None) | Err(_) => INVALID_SCORE,
    }
}

/// # Safety
/// Both pointers must reference valid buffers for their corresponding lengths.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_benchmark_policy_v1_count_different_rgba_pixels(
    reference: *const u8,
    reference_length: usize,
    current: *const u8,
    current_length: usize,
    tolerance: u8,
) -> i64 {
    if reference.is_null() || current.is_null() {
        return -1;
    }

    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        let reference = std::slice::from_raw_parts(reference, reference_length);
        let current = std::slice::from_raw_parts(current, current_length);
        count_different_rgba_pixels(reference, current, tolerance)
    }));

    match result {
        Ok(Some(count)) => i64::try_from(count).unwrap_or(-1),
        Ok(None) | Err(_) => -1,
    }
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_benchmark_policy_v1_count_different_rgba_pixels,
        pcmonitor_benchmark_policy_v1_score, pcmonitor_benchmark_policy_v1_value, INVALID_SCORE,
    };

    #[test]
    fn value_endpoint_calculates_all_benchmark_metric_kinds() {
        assert_eq!(
            pcmonitor_benchmark_policy_v1_value(0, 10_000_000.0, 2.0),
            5.0
        );
        assert_eq!(
            pcmonitor_benchmark_policy_v1_value(1, 1_073_741_824.0, 2.0),
            0.5
        );
        assert_eq!(
            pcmonitor_benchmark_policy_v1_value(2, 2_000_000.0, 0.004),
            2.0
        );
        assert_eq!(
            pcmonitor_benchmark_policy_v1_value(3, 20_971_520.0, 2.0),
            10.0
        );
        assert_eq!(pcmonitor_benchmark_policy_v1_value(4, 10.0, 2.0), 5.0);
    }

    #[test]
    fn score_endpoint_returns_sentinel_for_invalid_inputs() {
        assert_eq!(pcmonitor_benchmark_policy_v1_score(0, 3.25), 32);
        assert_eq!(pcmonitor_benchmark_policy_v1_score(1, 2.5), 250);
        assert_eq!(pcmonitor_benchmark_policy_v1_score(2, 4.0), 250);
        assert_eq!(pcmonitor_benchmark_policy_v1_score(3, 10.5), 10);
        assert_eq!(pcmonitor_benchmark_policy_v1_score(4, 11.5), 12);
        assert_eq!(pcmonitor_benchmark_policy_v1_score(5, 1.0), INVALID_SCORE);
        assert_eq!(
            pcmonitor_benchmark_policy_v1_score(0, f64::NAN),
            INVALID_SCORE
        );
        assert!(pcmonitor_benchmark_policy_v1_value(5, 1.0, 1.0).is_nan());
    }

    #[test]
    fn gpu_frame_rate_score_endpoint_exports_scaled_round_to_even_score() {
        assert_eq!(
            super::pcmonitor_benchmark_policy_v1_gpu_frame_rate_score(60.0),
            6_000
        );
        assert_eq!(
            super::pcmonitor_benchmark_policy_v1_gpu_frame_rate_score(0.125),
            12
        );
        assert_eq!(
            super::pcmonitor_benchmark_policy_v1_gpu_frame_rate_score(f64::NAN),
            INVALID_SCORE
        );
    }

    #[test]
    fn rgba_integrity_endpoint_counts_different_pixels_and_rejects_null_buffers() {
        let reference = [10_u8, 20, 30, 255, 1, 2, 3, 255];
        let current = [23_u8, 20, 30, 0, 1, 2, 3, 0];
        assert_eq!(
            unsafe {
                pcmonitor_benchmark_policy_v1_count_different_rgba_pixels(
                    reference.as_ptr(),
                    reference.len(),
                    current.as_ptr(),
                    current.len(),
                    12,
                )
            },
            1
        );
        assert_eq!(
            unsafe {
                pcmonitor_benchmark_policy_v1_count_different_rgba_pixels(
                    std::ptr::null(),
                    0,
                    current.as_ptr(),
                    current.len(),
                    12,
                )
            },
            -1
        );
    }
}
