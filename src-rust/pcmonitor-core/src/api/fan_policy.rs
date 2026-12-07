use crate::domain::fan_policy::{
    apply_hysteresis, clamp_output, combine_demands, demand, limit_change,
    normalize_profile_numbers, parse_curve, protection_reason, FanMixMode, FanProfileNumbers,
    FanProtectionInput, FanRateLimitInput,
};
use std::ffi::{c_char, CStr};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::slice;

const MAX_CURVE_POINTS: usize = 512;

pub use crate::domain::fan_policy::FanCurvePoint as FfiFanCurvePoint;

/// # Safety
/// `text` must be null or a valid NUL-terminated UTF-8 string. If `output_points` is non-null,
/// it must cover `output_capacity` writable `FfiFanCurvePoint` values.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_fan_policy_v1_parse_curve(
    text: *const c_char,
    output_points: *mut FfiFanCurvePoint,
    output_capacity: u32,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if text.is_null() {
            return None;
        }
        let text = unsafe { CStr::from_ptr(text) }.to_str().ok()?;
        let points = parse_curve(text)?;
        let count = i32::try_from(points.len()).ok()?;
        if output_points.is_null() || (output_capacity as usize) < points.len() {
            return Some(count);
        }
        let output = unsafe { slice::from_raw_parts_mut(output_points, output_capacity as usize) };
        output[..points.len()].copy_from_slice(&points);
        Some(count)
    }));

    match result {
        Ok(Some(count)) => count,
        Ok(None) | Err(_) => 0,
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_fan_policy_v1_combine_demands(
    first: f64,
    second: f64,
    mode: i32,
) -> f64 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        let mode = match mode {
            0 => FanMixMode::Minimum,
            1 => FanMixMode::Average,
            2 => FanMixMode::Maximum,
            _ => return None,
        };
        combine_demands(first, second, mode)
    }));

    match result {
        Ok(Some(value)) => value,
        Ok(None) | Err(_) => f64::NAN,
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_fan_policy_v1_protection_reason(
    has_primary_temperature: i32,
    primary_temperature: f64,
    has_second_temperature: i32,
    second_temperature: f64,
    has_cpu_temperature: i32,
    cpu_temperature: f64,
    has_gpu_temperature: i32,
    gpu_temperature: f64,
    critical_temperature: f64,
    snapshot_age_seconds: f64,
    is_mix: i32,
    is_manual: i32,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        protection_reason(FanProtectionInput {
            primary_temperature: (has_primary_temperature != 0).then_some(primary_temperature),
            second_temperature: (has_second_temperature != 0).then_some(second_temperature),
            cpu_temperature: (has_cpu_temperature != 0).then_some(cpu_temperature),
            gpu_temperature: (has_gpu_temperature != 0).then_some(gpu_temperature),
            critical_temperature,
            snapshot_age_seconds,
            is_mix: is_mix != 0,
            is_manual: is_manual != 0,
        })
    }));

    match result {
        Ok(reason) => reason as i32,
        Err(_) => 2,
    }
}

/// # Safety
/// `profile` must be null or point to an aligned, readable and writable `FanProfileNumbers` value.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_fan_policy_v1_normalize_profile(
    profile: *mut FanProfileNumbers,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if profile.is_null() {
            return None;
        }
        let normalized = normalize_profile_numbers(unsafe { profile.read() });
        unsafe { profile.write(normalized) };
        Some(())
    }));

    match result {
        Ok(Some(())) => 1,
        Ok(None) | Err(_) => 0,
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_fan_policy_v1_clamp_output(
    desired: f64,
    minimum_percent: f64,
    maximum_percent: f64,
    allow_stop: i32,
) -> f64 {
    match catch_unwind(AssertUnwindSafe(|| {
        clamp_output(desired, minimum_percent, maximum_percent, allow_stop != 0)
    })) {
        Ok(Some(value)) => value,
        Ok(None) | Err(_) => f64::NAN,
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_fan_policy_v1_apply_hysteresis(
    temperature: f64,
    has_previous_temperature: i32,
    previous_temperature: f64,
    hysteresis: f64,
) -> f64 {
    match catch_unwind(AssertUnwindSafe(|| {
        apply_hysteresis(
            temperature,
            (has_previous_temperature != 0).then_some(previous_temperature),
            hysteresis,
        )
    })) {
        Ok(Some(value)) => value,
        Ok(None) | Err(_) => f64::NAN,
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_fan_policy_v1_limit_change(
    desired: f64,
    last_percent: f64,
    elapsed_seconds: f64,
    is_falling: i32,
    falling_seconds: f64,
    down_delay_seconds: f64,
    step_up_per_second: f64,
    step_down_per_second: f64,
) -> f64 {
    match catch_unwind(AssertUnwindSafe(|| {
        limit_change(FanRateLimitInput {
            desired,
            last_percent,
            elapsed_seconds,
            is_falling: is_falling != 0,
            falling_seconds,
            down_delay_seconds,
            step_up_per_second,
            step_down_per_second,
        })
    })) {
        Ok(Some(value)) => value,
        Ok(None) | Err(_) => f64::NAN,
    }
}

/// # Safety
/// When `use_curve` is non-zero, `points` must cover `point_count` readable `FanCurvePoint` values.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_fan_policy_v1_demand(
    temperature: f64,
    minimum_percent: f64,
    maximum_percent: f64,
    low_temperature: f64,
    high_temperature: f64,
    allow_stop: i32,
    use_curve: i32,
    points: *const FfiFanCurvePoint,
    point_count: u32,
) -> f64 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        let curve_points = if use_curve == 0 {
            None
        } else {
            let count = point_count as usize;
            if points.is_null() || !(2..=MAX_CURVE_POINTS).contains(&count) {
                return None;
            }
            Some(unsafe { slice::from_raw_parts(points, count) })
        };
        demand(
            temperature,
            minimum_percent,
            maximum_percent,
            low_temperature,
            high_temperature,
            allow_stop != 0,
            curve_points,
        )
    }));

    match result {
        Ok(Some(value)) => value,
        Ok(None) | Err(_) => f64::NAN,
    }
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_fan_policy_v1_apply_hysteresis, pcmonitor_fan_policy_v1_clamp_output,
        pcmonitor_fan_policy_v1_combine_demands, pcmonitor_fan_policy_v1_demand,
        pcmonitor_fan_policy_v1_limit_change, pcmonitor_fan_policy_v1_normalize_profile,
        pcmonitor_fan_policy_v1_parse_curve, pcmonitor_fan_policy_v1_protection_reason,
        FanProfileNumbers, FfiFanCurvePoint,
    };
    use std::ffi::CString;

    #[test]
    fn parse_curve_endpoint_reports_capacity_and_writes_sorted_points() {
        let text = CString::new("60:60;30:30").expect("static string contains no NUL");
        let required =
            unsafe { pcmonitor_fan_policy_v1_parse_curve(text.as_ptr(), std::ptr::null_mut(), 0) };
        assert_eq!(required, 2);

        let mut points = [FfiFanCurvePoint {
            temperature: 0.0,
            percent: 0.0,
        }; 2];
        let written =
            unsafe { pcmonitor_fan_policy_v1_parse_curve(text.as_ptr(), points.as_mut_ptr(), 2) };
        assert_eq!(written, 2);
        assert_eq!(points[0].temperature, 30.0);
        assert_eq!(points[1].temperature, 60.0);
    }

    #[test]
    fn parse_curve_endpoint_rejects_invalid_text_and_null_text() {
        let invalid = CString::new("30:30").expect("static string contains no NUL");
        assert_eq!(
            unsafe {
                pcmonitor_fan_policy_v1_parse_curve(invalid.as_ptr(), std::ptr::null_mut(), 0)
            },
            0
        );
        assert_eq!(
            unsafe {
                pcmonitor_fan_policy_v1_parse_curve(std::ptr::null(), std::ptr::null_mut(), 0)
            },
            0
        );
    }

    #[test]
    fn combine_demands_endpoint_maps_each_supported_mode() {
        assert_eq!(pcmonitor_fan_policy_v1_combine_demands(30.0, 70.0, 0), 30.0);
        assert_eq!(pcmonitor_fan_policy_v1_combine_demands(30.0, 70.0, 1), 50.0);
        assert_eq!(pcmonitor_fan_policy_v1_combine_demands(30.0, 70.0, 2), 70.0);
        assert!(pcmonitor_fan_policy_v1_combine_demands(30.0, 70.0, 3).is_nan());
    }

    #[test]
    fn protection_endpoint_preserves_critical_and_stale_decisions() {
        assert_eq!(
            pcmonitor_fan_policy_v1_protection_reason(
                1, 90.0, 0, 0.0, 0, 0.0, 0, 0.0, 90.0, 10.0, 1, 0
            ),
            1
        );
        assert_eq!(
            pcmonitor_fan_policy_v1_protection_reason(
                1, 70.0, 0, 0.0, 0, 0.0, 0, 0.0, 90.0, 5.01, 0, 0
            ),
            2
        );
        assert_eq!(
            pcmonitor_fan_policy_v1_protection_reason(
                0, 0.0, 0, 0.0, 1, 95.0, 0, 0.0, 90.0, 0.0, 0, 1
            ),
            1
        );
    }

    #[test]
    fn normalize_profile_endpoint_updates_numeric_fields() {
        let mut profile = FanProfileNumbers {
            minimum_percent: f64::NAN,
            maximum_percent: 10.0,
            manual_percent: 101.0,
            low_temperature: 120.0,
            high_temperature: f64::NAN,
            critical_temperature: 59.0,
            hysteresis: 16.0,
            step_up_per_second: 0.0,
            step_down_per_second: f64::INFINITY,
            down_delay_seconds: 100.0,
        };
        assert_eq!(
            unsafe { pcmonitor_fan_policy_v1_normalize_profile(&mut profile) },
            1
        );
        assert_eq!(profile.minimum_percent, 30.0);
        assert_eq!(profile.maximum_percent, 30.0);
        assert_eq!(profile.high_temperature, 80.0);
        assert_eq!(profile.step_down_per_second, 8.0);
    }

    #[test]
    fn normalize_profile_endpoint_rejects_null_pointer() {
        assert_eq!(
            unsafe { pcmonitor_fan_policy_v1_normalize_profile(std::ptr::null_mut()) },
            0
        );
    }

    #[test]
    fn clamp_endpoint_preserves_zero_rpm_opt_in() {
        assert_eq!(
            pcmonitor_fan_policy_v1_clamp_output(0.0, 0.0, 100.0, 1),
            0.0
        );
        assert_eq!(
            pcmonitor_fan_policy_v1_clamp_output(0.0, 0.0, 100.0, 0),
            20.0
        );
    }

    #[test]
    fn demand_endpoint_supports_curve_and_linear_modes() {
        let points = [
            FfiFanCurvePoint {
                temperature: 30.0,
                percent: 20.0,
            },
            FfiFanCurvePoint {
                temperature: 60.0,
                percent: 80.0,
            },
        ];
        let curve = unsafe {
            pcmonitor_fan_policy_v1_demand(
                45.0,
                20.0,
                100.0,
                30.0,
                80.0,
                0,
                1,
                points.as_ptr(),
                points.len() as u32,
            )
        };
        assert_eq!(curve, 50.0);
        let linear = unsafe {
            pcmonitor_fan_policy_v1_demand(55.0, 20.0, 100.0, 30.0, 80.0, 0, 0, std::ptr::null(), 0)
        };
        assert_eq!(linear, 60.0);
    }

    #[test]
    fn runtime_policy_endpoints_preserve_hysteresis_and_rate_limits() {
        assert_eq!(
            pcmonitor_fan_policy_v1_apply_hysteresis(59.0, 1, 60.0, 2.0),
            60.0
        );
        assert_eq!(
            pcmonitor_fan_policy_v1_limit_change(20.0, 70.0, 1.0, 1, 3.0, 3.0, 25.0, 8.0),
            62.0
        );
    }
}
