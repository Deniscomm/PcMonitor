#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub(crate) enum BenchmarkMetric {
    CpuOperations = 0,
    MemoryBandwidth = 1,
    MemoryLatency = 2,
    DiskThroughput = 3,
    DiskOperations = 4,
}

impl BenchmarkMetric {
    pub(crate) fn from_ffi_value(value: i32) -> Option<Self> {
        match value {
            0 => Some(Self::CpuOperations),
            1 => Some(Self::MemoryBandwidth),
            2 => Some(Self::MemoryLatency),
            3 => Some(Self::DiskThroughput),
            4 => Some(Self::DiskOperations),
            _ => None,
        }
    }
}

pub(crate) fn calculate_value(
    metric: BenchmarkMetric,
    amount: f64,
    elapsed_seconds: f64,
) -> Option<f64> {
    if !amount.is_finite() || !elapsed_seconds.is_finite() {
        return None;
    }

    let seconds = elapsed_seconds.max(0.001);
    let value = match metric {
        BenchmarkMetric::CpuOperations => amount / seconds / 1_000_000.0,
        BenchmarkMetric::MemoryBandwidth => amount / seconds / 1_073_741_824.0,
        BenchmarkMetric::MemoryLatency => seconds * 1_000_000_000.0 / amount.max(1.0),
        BenchmarkMetric::DiskThroughput => amount / seconds / 1_048_576.0,
        BenchmarkMetric::DiskOperations => amount / seconds,
    };

    value.is_finite().then_some(value)
}

pub(crate) fn calculate_score(metric: BenchmarkMetric, value: f64) -> Option<i32> {
    if !value.is_finite() {
        return None;
    }

    let raw_score = match metric {
        BenchmarkMetric::CpuOperations => value * 10.0,
        BenchmarkMetric::MemoryBandwidth => value * 100.0,
        BenchmarkMetric::MemoryLatency => 1_000.0 / value.max(0.001),
        BenchmarkMetric::DiskThroughput | BenchmarkMetric::DiskOperations => value,
    };
    rounded_score(raw_score)
}

pub(crate) fn calculate_gpu_frame_rate_score(average_fps: f64) -> Option<i32> {
    rounded_score(average_fps * 100.0)
}

fn rounded_score(raw_score: f64) -> Option<i32> {
    if !raw_score.is_finite() || raw_score < f64::from(i32::MIN) || raw_score > f64::from(i32::MAX)
    {
        return None;
    }

    Some(raw_score.round_ties_even() as i32)
}

pub(crate) fn count_different_rgba_pixels(
    reference: &[u8],
    current: &[u8],
    tolerance: u8,
) -> Option<u64> {
    if reference.is_empty() || reference.len() != current.len() || reference.len() % 4 != 0 {
        return None;
    }

    let different = reference
        .chunks_exact(4)
        .zip(current.chunks_exact(4))
        .filter(|(expected, actual)| {
            expected[..3]
                .iter()
                .zip(&actual[..3])
                .any(|(expected, actual)| (*expected).abs_diff(*actual) > tolerance)
        })
        .count();

    u64::try_from(different).ok()
}

#[cfg(test)]
mod tests {
    use super::{
        calculate_gpu_frame_rate_score, calculate_score, calculate_value,
        count_different_rgba_pixels, BenchmarkMetric,
    };

    #[test]
    fn benchmark_values_preserve_units_and_minimum_duration() {
        assert_eq!(
            calculate_value(BenchmarkMetric::CpuOperations, 10_000_000.0, 2.0),
            Some(5.0)
        );
        assert_eq!(
            calculate_value(BenchmarkMetric::MemoryBandwidth, 1_073_741_824.0, 2.0),
            Some(0.5)
        );
        assert_eq!(
            calculate_value(BenchmarkMetric::MemoryLatency, 2_000_000.0, 0.004),
            Some(2.0)
        );
        assert_eq!(
            calculate_value(BenchmarkMetric::DiskThroughput, 20_971_520.0, 2.0),
            Some(10.0)
        );
        assert_eq!(
            calculate_value(BenchmarkMetric::DiskOperations, 10.0, 2.0),
            Some(5.0)
        );
        assert_eq!(
            calculate_value(BenchmarkMetric::DiskOperations, 10.0, 0.0),
            Some(10_000.0)
        );
    }

    #[test]
    fn value_calculation_rejects_non_finite_inputs_and_overflow() {
        assert_eq!(
            calculate_value(BenchmarkMetric::CpuOperations, f64::NAN, 1.0),
            None
        );
        assert_eq!(
            calculate_value(BenchmarkMetric::DiskOperations, 1.0, f64::INFINITY),
            None
        );
        assert_eq!(
            calculate_value(BenchmarkMetric::CpuOperations, f64::MAX, 0.001),
            None
        );
    }

    #[test]
    fn score_calculation_preserves_ties_to_even_and_metric_scales() {
        assert_eq!(
            calculate_score(BenchmarkMetric::CpuOperations, 3.25),
            Some(32)
        );
        assert_eq!(
            calculate_score(BenchmarkMetric::MemoryBandwidth, 2.5),
            Some(250)
        );
        assert_eq!(
            calculate_score(BenchmarkMetric::MemoryLatency, 4.0),
            Some(250)
        );
        assert_eq!(
            calculate_score(BenchmarkMetric::DiskThroughput, 10.5),
            Some(10)
        );
        assert_eq!(
            calculate_score(BenchmarkMetric::DiskOperations, 11.5),
            Some(12)
        );
    }

    #[test]
    fn score_calculation_rejects_non_finite_or_out_of_range_results() {
        assert_eq!(
            calculate_score(BenchmarkMetric::DiskOperations, f64::NAN),
            None
        );
        assert_eq!(
            calculate_score(BenchmarkMetric::CpuOperations, f64::MAX),
            None
        );
        assert_eq!(
            calculate_score(BenchmarkMetric::DiskOperations, f64::from(i32::MAX) + 1.0),
            None
        );
    }

    #[test]
    fn gpu_frame_rate_score_preserves_scaling_and_ties_to_even() {
        assert_eq!(calculate_gpu_frame_rate_score(60.0), Some(6_000));
        assert_eq!(calculate_gpu_frame_rate_score(0.125), Some(12));
        assert_eq!(calculate_gpu_frame_rate_score(f64::NAN), None);
    }

    #[test]
    fn ffi_metric_codes_are_stable_and_invalid_codes_are_rejected() {
        assert_eq!(
            BenchmarkMetric::from_ffi_value(0),
            Some(BenchmarkMetric::CpuOperations)
        );
        assert_eq!(
            BenchmarkMetric::from_ffi_value(4),
            Some(BenchmarkMetric::DiskOperations)
        );
        assert_eq!(BenchmarkMetric::from_ffi_value(-1), None);
        assert_eq!(BenchmarkMetric::from_ffi_value(5), None);
    }

    #[test]
    fn rgba_integrity_count_checks_rgb_strictly_above_tolerance_and_ignores_alpha() {
        assert_eq!(
            count_different_rgba_pixels(&[10, 20, 30, 255], &[22, 32, 42, 0], 12),
            Some(0)
        );
        assert_eq!(
            count_different_rgba_pixels(&[10, 20, 30, 255], &[23, 20, 30, 0], 12),
            Some(1)
        );
    }

    #[test]
    fn rgba_integrity_rejects_mismatched_empty_and_misaligned_buffers() {
        assert_eq!(count_different_rgba_pixels(&[], &[], 12), None);
        assert_eq!(
            count_different_rgba_pixels(&[0, 0, 0, 0], &[0, 0, 0, 0, 0], 12),
            None
        );
        assert_eq!(
            count_different_rgba_pixels(&[0, 0, 0], &[0, 0, 0], 12),
            None
        );
    }
}
