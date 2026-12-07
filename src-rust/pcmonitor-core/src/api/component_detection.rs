use crate::domain::component_detection::{cpu_suggests_integrated_npu, is_npu_device_name};
use std::ffi::{c_char, CStr};

/// # Safety
/// `name` must be null or point to a valid NUL-terminated string.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_component_detection_v1_is_npu_device_name(
    name: *const c_char,
) -> i32 {
    if name.is_null() {
        return 0;
    }

    let matches = unsafe { CStr::from_ptr(name) }
        .to_str()
        .is_ok_and(is_npu_device_name);
    i32::from(matches)
}

/// # Safety
/// `name` must be null or point to a valid NUL-terminated string.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_component_detection_v1_cpu_suggests_integrated_npu(
    name: *const c_char,
) -> i32 {
    if name.is_null() {
        return 0;
    }

    let matches = unsafe { CStr::from_ptr(name) }
        .to_str()
        .is_ok_and(cpu_suggests_integrated_npu);
    i32::from(matches)
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_component_detection_v1_cpu_suggests_integrated_npu,
        pcmonitor_component_detection_v1_is_npu_device_name,
    };
    use std::ffi::CString;

    #[test]
    fn device_endpoint_returns_detection_boolean() {
        let name = CString::new("Qualcomm Hexagon").expect("static string contains no NUL");
        assert_eq!(
            unsafe { pcmonitor_component_detection_v1_is_npu_device_name(name.as_ptr()) },
            1
        );
        assert_eq!(
            unsafe { pcmonitor_component_detection_v1_is_npu_device_name(std::ptr::null()) },
            0
        );
    }

    #[test]
    fn cpu_endpoint_returns_integrated_npu_fallback_boolean() {
        let name = CString::new("Intel Core Ultra 7").expect("static string contains no NUL");
        assert_eq!(
            unsafe { pcmonitor_component_detection_v1_cpu_suggests_integrated_npu(name.as_ptr()) },
            1
        );
        assert_eq!(
            unsafe {
                pcmonitor_component_detection_v1_cpu_suggests_integrated_npu(std::ptr::null())
            },
            0
        );
    }
}
