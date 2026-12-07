use crate::domain::diagnostics_policy::{
    observe_alerts, observe_sensor_presence, AlertMeasurement, AlertPolicyState, SensorDescriptor,
    SensorPresencePolicyState,
};
use serde::{de::DeserializeOwned, Deserialize, Serialize};
use std::ffi::{c_char, CStr, CString};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::ptr;

const REQUEST_SCHEMA_VERSION: u32 = 1;

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct SensorPresenceRequest {
    schema_version: u32,
    state: SensorPresencePolicyState,
    readings: Vec<SensorDescriptor>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct SensorPresenceResponse {
    state: SensorPresencePolicyState,
    appeared: Vec<String>,
    disappeared: Vec<String>,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct AlertPolicyRequest {
    schema_version: u32,
    state: AlertPolicyState,
    measurements: Vec<AlertMeasurement>,
    timestamp_ticks: i64,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct AlertPolicyResponse {
    state: AlertPolicyState,
    events: Vec<crate::domain::diagnostics_policy::AlertEvent>,
}

/// Evaluates sensor presence transitions from a UTF-8 JSON request.
///
/// # Safety
/// `input` must point to a valid, NUL-terminated UTF-8 string for this call.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_diagnostics_policy_v1_observe_presence(
    input: *const c_char,
) -> *mut c_char {
    unsafe {
        process_json(input, |request: SensorPresenceRequest| {
            if request.schema_version != REQUEST_SCHEMA_VERSION
                || request.state.schema_version != REQUEST_SCHEMA_VERSION
            {
                return None;
            }
            let (state, change) = observe_sensor_presence(request.state, &request.readings);
            Some(SensorPresenceResponse {
                state,
                appeared: change.appeared,
                disappeared: change.disappeared,
            })
        })
    }
}

/// Evaluates alert state transitions from a UTF-8 JSON request.
///
/// # Safety
/// `input` must point to a valid, NUL-terminated UTF-8 string for this call.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_diagnostics_policy_v1_observe_alerts(
    input: *const c_char,
) -> *mut c_char {
    unsafe {
        process_json(input, |request: AlertPolicyRequest| {
            if request.schema_version != REQUEST_SCHEMA_VERSION
                || request.state.schema_version != REQUEST_SCHEMA_VERSION
            {
                return None;
            }
            let result =
                observe_alerts(request.state, request.measurements, request.timestamp_ticks);
            Some(AlertPolicyResponse {
                state: result.state,
                events: result.events,
            })
        })
    }
}

/// Releases a JSON response allocated by the diagnostics policy API.
///
/// # Safety
/// `response` must be null or a pointer returned by this module's JSON API, exactly once.
#[no_mangle]
pub unsafe extern "C" fn pcmonitor_diagnostics_policy_v1_free_string(response: *mut c_char) {
    if !response.is_null() {
        unsafe {
            drop(CString::from_raw(response));
        }
    }
}

unsafe fn process_json<Request, Response>(
    input: *const c_char,
    process: impl FnOnce(Request) -> Option<Response>,
) -> *mut c_char
where
    Request: DeserializeOwned,
    Response: Serialize,
{
    if input.is_null() {
        return ptr::null_mut();
    }

    let result = catch_unwind(AssertUnwindSafe(|| {
        let input = unsafe { CStr::from_ptr(input) }.to_str().ok()?;
        let request = serde_json::from_str(input).ok()?;
        let response = process(request)?;
        let json = serde_json::to_string(&response).ok()?;
        CString::new(json).ok().map(CString::into_raw)
    }));

    match result {
        Ok(Some(response)) => response,
        Ok(None) | Err(_) => ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn pcmonitor_diagnostics_policy_v1_alert_level(
    value: f64,
    warning: f64,
    critical: f64,
) -> i32 {
    crate::domain::diagnostics_policy::classify_alert(value, warning, critical) as i32
}

#[no_mangle]
pub extern "C" fn pcmonitor_diagnostics_policy_v1_inventory_is_stable(
    previous_count: i32,
    current_count: i32,
    overlap_count: i32,
) -> i32 {
    let previous_count = usize::try_from(previous_count).unwrap_or_default();
    let current_count = usize::try_from(current_count).unwrap_or_default();
    let overlap_count = usize::try_from(overlap_count).unwrap_or_default();

    i32::from(crate::domain::diagnostics_policy::inventories_are_stable(
        previous_count,
        current_count,
        overlap_count,
    ))
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_diagnostics_policy_v1_alert_level, pcmonitor_diagnostics_policy_v1_free_string,
        pcmonitor_diagnostics_policy_v1_inventory_is_stable,
        pcmonitor_diagnostics_policy_v1_observe_alerts,
        pcmonitor_diagnostics_policy_v1_observe_presence,
    };
    use serde_json::Value;
    use std::ffi::{CStr, CString};

    #[test]
    fn ffi_alert_level_matches_domain_policy() {
        assert_eq!(
            pcmonitor_diagnostics_policy_v1_alert_level(69.9, 70.0, 90.0),
            0
        );
        assert_eq!(
            pcmonitor_diagnostics_policy_v1_alert_level(70.0, 70.0, 90.0),
            1
        );
        assert_eq!(
            pcmonitor_diagnostics_policy_v1_alert_level(90.0, 70.0, 90.0),
            2
        );
    }

    #[test]
    fn ffi_inventory_policy_rejects_negative_counts() {
        assert_eq!(
            pcmonitor_diagnostics_policy_v1_inventory_is_stable(-1, 5, 5),
            0
        );
        assert_eq!(
            pcmonitor_diagnostics_policy_v1_inventory_is_stable(10, 10, 9),
            1
        );
    }

    #[test]
    fn presence_json_endpoint_returns_initialized_state() {
        let request = CString::new(
            r#"{"schemaVersion":1,"state":{"schemaVersion":1,"states":{},"candidateInventory":null,"stableSnapshots":0,"initialized":false},"readings":[{"id":"cpu/temp","name":"CPU / Temperature"}]}"#,
        )
        .expect("valid json string");
        let response =
            unsafe { pcmonitor_diagnostics_policy_v1_observe_presence(request.as_ptr()) };
        assert!(!response.is_null());
        let json = unsafe { CStr::from_ptr(response) }
            .to_str()
            .expect("utf-8 response");
        let parsed: Value = serde_json::from_str(json).expect("valid response json");
        assert_eq!(parsed["state"]["stableSnapshots"], 1);
        assert_eq!(parsed["state"]["initialized"], false);
        unsafe {
            pcmonitor_diagnostics_policy_v1_free_string(response);
        }
    }

    #[test]
    fn alert_json_endpoint_returns_started_event_and_state() {
        let request = CString::new(
            r#"{"schemaVersion":1,"state":{"schemaVersion":1,"active":{}},"measurements":[{"id":"metric:cpu","name":"CPU load","nameKey":"log.metric.cpu_load","value":95.0,"warningThreshold":70.0,"criticalThreshold":90.0,"unit":"%"}],"timestampTicks":100}"#,
        )
        .expect("valid json string");
        let response = unsafe { pcmonitor_diagnostics_policy_v1_observe_alerts(request.as_ptr()) };
        assert!(!response.is_null());
        let json = unsafe { CStr::from_ptr(response) }
            .to_str()
            .expect("utf-8 response");
        let parsed: Value = serde_json::from_str(json).expect("valid response json");
        assert_eq!(parsed["events"][0]["transition"], 0);
        assert_eq!(parsed["events"][0]["severityLevel"], 2);
        unsafe {
            pcmonitor_diagnostics_policy_v1_free_string(response);
        }
    }
}
