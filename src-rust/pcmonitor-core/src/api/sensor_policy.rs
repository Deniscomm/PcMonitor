use crate::monitoring::{is_automatically_plausible, is_threshold_sensor, SensorType};
use std::ffi::{c_char, CStr};
use std::panic::{catch_unwind, AssertUnwindSafe};

/// # Safety
/// `sensor_name` must be null or a valid, NUL-terminated UTF-8 string for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_sensor_policy_v1_is_threshold_sensor(
    is_temperature: i32,
    sensor_name: *const c_char,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        if is_temperature == 0 || sensor_name.is_null() {
            return Some(false);
        }
        let name = CStr::from_ptr(sensor_name).to_str().ok()?;
        Some(is_threshold_sensor(SensorType::Temperature, name))
    }));

    match result {
        Ok(Some(is_threshold)) => i32::from(is_threshold),
        Ok(None) | Err(_) => 0,
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_sensor_policy_v1_is_automatically_plausible(
    is_temperature: i32,
    value: f64,
    maximum_temperature: f64,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        is_automatically_plausible(is_temperature != 0, value, maximum_temperature)
    }));

    match result {
        Ok(is_plausible) => i32::from(is_plausible),
        Err(_) => 0,
    }
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_sensor_policy_v1_is_automatically_plausible,
        pcmonitor_sensor_policy_v1_is_threshold_sensor,
    };
    use std::ffi::CString;

    #[test]
    fn threshold_sensor_endpoint_preserves_temperature_and_name_rules() {
        let english = CString::new("Warning Temperature").expect("static string contains no NUL");
        let russian = CString::new("Порог температуры").expect("static string contains no NUL");
        let ordinary = CString::new("Core temperature").expect("static string contains no NUL");
        assert_eq!(
            unsafe { pcmonitor_sensor_policy_v1_is_threshold_sensor(1, english.as_ptr()) },
            1
        );
        assert_eq!(
            unsafe { pcmonitor_sensor_policy_v1_is_threshold_sensor(1, russian.as_ptr()) },
            1
        );
        assert_eq!(
            unsafe { pcmonitor_sensor_policy_v1_is_threshold_sensor(1, ordinary.as_ptr()) },
            0
        );
        assert_eq!(
            unsafe { pcmonitor_sensor_policy_v1_is_threshold_sensor(0, english.as_ptr()) },
            0
        );
    }

    #[test]
    fn threshold_sensor_endpoint_handles_null_names_without_panicking() {
        assert_eq!(
            unsafe { pcmonitor_sensor_policy_v1_is_threshold_sensor(1, std::ptr::null()) },
            0
        );
    }

    #[test]
    fn automatic_plausibility_endpoint_preserves_strict_boundary() {
        assert_eq!(
            pcmonitor_sensor_policy_v1_is_automatically_plausible(1, 99.9, 100.0),
            1
        );
        assert_eq!(
            pcmonitor_sensor_policy_v1_is_automatically_plausible(1, 100.0, 100.0),
            0
        );
        assert_eq!(
            pcmonitor_sensor_policy_v1_is_automatically_plausible(0, f64::NAN, 100.0),
            1
        );
    }
}
