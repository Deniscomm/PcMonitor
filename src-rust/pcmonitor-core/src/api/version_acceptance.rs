use crate::application::version_acceptance as service;
use std::ffi::{c_char, CStr};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::path::Path;

/// # Safety
/// `directory` and `version` must point to valid NUL-terminated UTF-8 strings for the call duration.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_update_acceptance_v1_should_show(
    directory: *const c_char,
    version: *const c_char,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        let directory = read_utf8(directory)?;
        let version = read_utf8(version)?;
        service::should_show_indicator(Path::new(&directory), &version)
    }));

    match result {
        Ok(Ok(true)) => 1,
        Ok(Ok(false)) => 0,
        Ok(Err(_)) | Err(_) => -1,
    }
}

/// # Safety
/// `directory` and `version` must point to valid NUL-terminated UTF-8 strings for the call duration.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_update_acceptance_v1_accept_current(
    directory: *const c_char,
    version: *const c_char,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        let directory = read_utf8(directory)?;
        let version = read_utf8(version)?;
        service::accept_current_version(Path::new(&directory), &version)
    }));

    match result {
        Ok(Ok(())) => 0,
        Ok(Err(_)) | Err(_) => -1,
    }
}

unsafe fn read_utf8(value: *const c_char) -> Result<String, String> {
    if value.is_null() {
        return Err("input string pointer is null".to_owned());
    }

    unsafe { CStr::from_ptr(value) }
        .to_str()
        .map(str::to_owned)
        .map_err(|error| format!("input string is not valid UTF-8: {error}"))
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_update_acceptance_v1_accept_current, pcmonitor_update_acceptance_v1_should_show,
    };

    #[test]
    fn endpoints_reject_null_strings_without_panicking() {
        assert_eq!(
            unsafe {
                pcmonitor_update_acceptance_v1_should_show(std::ptr::null(), std::ptr::null())
            },
            -1
        );
        assert_eq!(
            unsafe {
                pcmonitor_update_acceptance_v1_accept_current(std::ptr::null(), std::ptr::null())
            },
            -1
        );
    }
}
