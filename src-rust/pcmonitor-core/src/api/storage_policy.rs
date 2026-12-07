use crate::domain::storage_policy::{
    classify_test_component, detect_kind, disk_is_unhealthy, used_percent, DetectedStorageKind,
    TestComponentStorageKind,
};
use std::ffi::{c_char, CStr};
use std::panic::{catch_unwind, AssertUnwindSafe};

#[no_mangle]
pub extern "C" fn pcmonitor_storage_policy_v1_used_percent(size_gb: f64, free_gb: f64) -> f64 {
    catch_unwind(AssertUnwindSafe(|| used_percent(size_gb, free_gb))).unwrap_or(f64::NAN)
}

/// # Safety
/// Both pointers must reference valid, NUL-terminated UTF-8 strings for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_storage_policy_v1_detect_kind(
    bus_type: *const c_char,
    model: *const c_char,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        let bus_type = read_utf8(bus_type)?;
        let model = read_utf8(model)?;
        Some(detect_kind(&bus_type, &model) as i32)
    }));

    match result {
        Ok(Some(kind)) => kind,
        Ok(None) | Err(_) => DetectedStorageKind::Other as i32,
    }
}

unsafe fn read_utf8(value: *const c_char) -> Option<String> {
    if value.is_null() {
        return None;
    }

    unsafe { CStr::from_ptr(value) }
        .to_str()
        .ok()
        .map(str::to_owned)
}

/// # Safety
/// All strings must be valid NUL-terminated UTF-8 pointers for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_storage_policy_v1_classify_test_component(
    model: *const c_char,
    interface_type: *const c_char,
    media_type: *const c_char,
    size_gb: f64,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        let model = read_utf8(model)?;
        let interface_type = read_utf8(interface_type)?;
        let media_type = read_utf8(media_type)?;
        Some(classify_test_component(&model, &interface_type, &media_type, size_gb) as i32)
    }));

    match result {
        Ok(Some(kind)) => kind,
        Ok(None) | Err(_) => TestComponentStorageKind::Sata as i32,
    }
}

/// # Safety
/// `health_status` may be null; otherwise it must point to a valid NUL-terminated UTF-8 string.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_storage_policy_v1_disk_is_unhealthy(
    health_status: *const c_char,
    read_errors: f64,
    write_errors: f64,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        let health_status = read_utf8(health_status)?;
        Some(i32::from(disk_is_unhealthy(
            &health_status,
            read_errors,
            write_errors,
        )))
    }));

    match result {
        Ok(Some(unhealthy)) => unhealthy,
        Ok(None) | Err(_) => 1,
    }
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_storage_policy_v1_classify_test_component,
        pcmonitor_storage_policy_v1_detect_kind, pcmonitor_storage_policy_v1_disk_is_unhealthy,
        pcmonitor_storage_policy_v1_used_percent,
    };
    use std::ffi::CString;

    #[test]
    fn used_percent_endpoint_preserves_volume_calculation() {
        assert_eq!(pcmonitor_storage_policy_v1_used_percent(80.0, 20.0), 75.0);
        assert_eq!(pcmonitor_storage_policy_v1_used_percent(0.0, 0.0), 0.0);
    }

    #[test]
    fn detect_kind_endpoint_maps_to_storage_device_kind_values() {
        let bus_type = CString::new("SATA").expect("static string contains no NUL");
        let model = CString::new("Portable SSD").expect("static string contains no NUL");
        let result =
            unsafe { pcmonitor_storage_policy_v1_detect_kind(bus_type.as_ptr(), model.as_ptr()) };
        assert_eq!(result, 2);
    }

    #[test]
    fn detect_kind_endpoint_rejects_null_inputs_without_panicking() {
        let result =
            unsafe { pcmonitor_storage_policy_v1_detect_kind(std::ptr::null(), std::ptr::null()) };
        assert_eq!(result, 5);
    }

    #[test]
    fn disk_health_endpoint_exports_status_and_error_verdicts() {
        let healthy = CString::new("Healthy").expect("static string contains no NUL");
        assert_eq!(
            unsafe { pcmonitor_storage_policy_v1_disk_is_unhealthy(healthy.as_ptr(), 0.0, 0.0) },
            0
        );

        let degraded = CString::new("Degraded").expect("static string contains no NUL");
        assert_eq!(
            unsafe { pcmonitor_storage_policy_v1_disk_is_unhealthy(degraded.as_ptr(), 0.0, 0.0) },
            1
        );
        assert_eq!(
            unsafe { pcmonitor_storage_policy_v1_disk_is_unhealthy(healthy.as_ptr(), 1.0, 0.0) },
            1
        );
        assert_eq!(
            unsafe { pcmonitor_storage_policy_v1_disk_is_unhealthy(std::ptr::null(), 0.0, 0.0) },
            1
        );
    }

    #[test]
    fn test_component_endpoint_exports_stable_category_codes() {
        let model = CString::new("NVMe SSD").expect("static string contains no NUL");
        let interface_type = CString::new("SCSI").expect("static string contains no NUL");
        let media_type = CString::new("Fixed").expect("static string contains no NUL");
        let result = unsafe {
            pcmonitor_storage_policy_v1_classify_test_component(
                model.as_ptr(),
                interface_type.as_ptr(),
                media_type.as_ptr(),
                100.0,
            )
        };
        assert_eq!(result, 0);
    }
}
