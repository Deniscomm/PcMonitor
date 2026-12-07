use crate::application::diagnostic_logging as service;
use crate::infrastructure::diagnostic_log_store::{DiagnosticLogConfig, PreviousSession};
use serde::{Deserialize, Serialize};
use std::ffi::{c_char, CStr, CString};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::path::PathBuf;
use std::ptr;

#[derive(Debug, Deserialize)]
#[serde(tag = "operation", rename_all = "snake_case")]
enum Request {
    #[serde(rename_all = "camelCase")]
    Initialize {
        log_path: String,
        fatal_path: String,
        session_path: String,
        fatal_marker_path: String,
        session_id: String,
        session_marker: String,
        now_millis: i64,
    },
    #[serde(rename_all = "camelCase")]
    Append { line: String, now_millis: i64 },
    #[serde(rename_all = "camelCase")]
    Flush { durable: bool, now_millis: i64 },
    #[serde(rename_all = "camelCase")]
    FatalSnapshot { header: String, now_millis: i64 },
    #[serde(rename_all = "camelCase")]
    EndSession {
        line: Option<String>,
        now_millis: i64,
    },
    #[serde(rename_all = "camelCase")]
    Close { now_millis: i64 },
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct Response {
    ok: bool,
    removed_entries: usize,
    previous_session: u8,
    error: Option<String>,
}

impl Response {
    fn success() -> Self {
        Self {
            ok: true,
            removed_entries: 0,
            previous_session: 0,
            error: None,
        }
    }

    fn failure(error: impl Into<String>) -> Self {
        Self {
            ok: false,
            removed_entries: 0,
            previous_session: 0,
            error: Some(error.into()),
        }
    }
}

fn handle_request(request: Request) -> Response {
    match request {
        Request::Initialize {
            log_path,
            fatal_path,
            session_path,
            fatal_marker_path,
            session_id,
            session_marker,
            now_millis,
        } => match service::initialize(DiagnosticLogConfig {
            log_path: PathBuf::from(log_path),
            fatal_path: PathBuf::from(fatal_path),
            session_path: PathBuf::from(session_path),
            fatal_marker_path: PathBuf::from(fatal_marker_path),
            session_id,
            session_marker,
            now_millis,
        }) {
            Ok(result) => Response {
                ok: true,
                removed_entries: result.removed_entries,
                previous_session: previous_session_code(result.previous_session),
                error: None,
            },
            Err(error) => Response::failure(error),
        },
        Request::Append { line, now_millis } => match service::append(&line, now_millis) {
            Ok(removed_entries) => Response {
                removed_entries,
                ..Response::success()
            },
            Err(error) => Response::failure(error),
        },
        Request::Flush {
            durable,
            now_millis,
        } => response_for(service::flush(durable, now_millis)),
        Request::FatalSnapshot { header, now_millis } => {
            response_for(service::write_fatal_snapshot(&header, now_millis))
        }
        Request::EndSession { line, now_millis } => {
            response_for(service::end_session(line.as_deref(), now_millis))
        }
        Request::Close { now_millis } => response_for(service::close(now_millis)),
    }
}

fn previous_session_code(previous_session: PreviousSession) -> u8 {
    match previous_session {
        PreviousSession::None => 0,
        PreviousSession::Unclean => 1,
        PreviousSession::Fatal => 2,
    }
}

fn response_for(result: Result<(), String>) -> Response {
    result.map_or_else(Response::failure, |_| Response::success())
}

fn response_json(input: &str) -> String {
    let response = match serde_json::from_str::<Request>(input) {
        Ok(request) => handle_request(request),
        Err(error) => Response::failure(error.to_string()),
    };
    match serde_json::to_string(&response) {
        Ok(json) => json,
        Err(_) => String::from("{\"ok\":false,\"error\":\"response serialization failed\"}"),
    }
}

/// # Safety
/// `request` must be null or point to a valid NUL-terminated UTF-8 string.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_log_v1_command(request: *const c_char) -> *mut c_char {
    match catch_unwind(AssertUnwindSafe(|| {
        if request.is_null() {
            return ptr::null_mut();
        }
        let input = unsafe { CStr::from_ptr(request) }.to_string_lossy();
        match CString::new(response_json(&input)) {
            Ok(response) => response.into_raw(),
            Err(_) => ptr::null_mut(),
        }
    })) {
        Ok(response) => response,
        Err(_) => ptr::null_mut(),
    }
}

/// # Safety
/// `value` must be null or a string returned by this module's command endpoint.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_log_v1_free_string(value: *mut c_char) {
    if value.is_null() {
        return;
    }
    let _ = catch_unwind(AssertUnwindSafe(|| unsafe {
        drop(CString::from_raw(value));
    }));
}

#[cfg(test)]
mod tests {
    use super::{handle_request, Request};

    #[test]
    fn invalid_request_returns_an_error_response_without_panicking() {
        let response = super::response_json("not-json");
        assert!(response.contains("\"ok\":false"));
        assert!(response.contains("\"error\""));
    }

    #[test]
    fn append_before_initialization_is_reported_as_a_store_error() {
        let response = handle_request(Request::Append {
            line: "2026-12-04 12:00:00 +03:00 [INFO] EN: test".to_owned(),
            now_millis: 1_797_000_000_000,
        });
        assert!(!response.ok);
        assert!(response.error.is_some());
    }
}
