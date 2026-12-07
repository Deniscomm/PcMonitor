use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

const STATE_VERSION: u32 = 1;
const STABLE_SNAPSHOT_COUNT: u32 = 2;
const TRANSITION_SAMPLE_COUNT: u32 = 3;
const STALE_SAMPLE_COUNT: u32 = 30;
const ALERT_MISSING_SAMPLE_LIMIT: u32 = 3;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub(crate) enum AlertLevel {
    Normal = 0,
    Warning = 1,
    Critical = 2,
}

pub(crate) fn classify_alert(value: f64, warning: f64, critical: f64) -> AlertLevel {
    if value >= critical {
        AlertLevel::Critical
    } else if value >= warning {
        AlertLevel::Warning
    } else {
        AlertLevel::Normal
    }
}

pub(crate) fn inventories_are_stable(
    previous_count: usize,
    current_count: usize,
    overlap_count: usize,
) -> bool {
    let smaller_count = previous_count.min(current_count);
    if smaller_count == 0 {
        return false;
    }

    let count_tolerance = (smaller_count / 20).max(2);
    previous_count.abs_diff(current_count) <= count_tolerance
        && overlap_count.saturating_mul(10) >= smaller_count.saturating_mul(9)
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct SensorDescriptor {
    pub(crate) id: String,
    pub(crate) name: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct SensorPresenceState {
    pub(crate) name: String,
    pub(crate) present: bool,
    pub(crate) present_samples: u32,
    pub(crate) missing_samples: u32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct SensorPresencePolicyState {
    pub(crate) schema_version: u32,
    pub(crate) states: BTreeMap<String, SensorPresenceState>,
    pub(crate) candidate_inventory: Option<BTreeMap<String, String>>,
    pub(crate) stable_snapshots: u32,
    pub(crate) initialized: bool,
}

impl Default for SensorPresencePolicyState {
    fn default() -> Self {
        Self {
            schema_version: STATE_VERSION,
            states: BTreeMap::new(),
            candidate_inventory: None,
            stable_snapshots: 0,
            initialized: false,
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub(crate) struct SensorPresenceChange {
    pub(crate) appeared: Vec<String>,
    pub(crate) disappeared: Vec<String>,
}

pub(crate) fn observe_sensor_presence(
    mut state: SensorPresencePolicyState,
    readings: &[SensorDescriptor],
) -> (SensorPresencePolicyState, SensorPresenceChange) {
    let current = readings
        .iter()
        .map(|reading| (reading.id.clone(), reading.name.clone()))
        .collect::<BTreeMap<_, _>>();

    if !state.initialized {
        stabilize_initial_inventory(&mut state, current);
        return (
            state,
            SensorPresenceChange {
                appeared: Vec::new(),
                disappeared: Vec::new(),
            },
        );
    }

    let mut appeared = Vec::new();
    let mut disappeared = Vec::new();

    for (id, sensor_state) in &mut state.states {
        if let Some(name) = current.get(id) {
            sensor_state.name.clone_from(name);
            sensor_state.missing_samples = 0;
            if !sensor_state.present {
                sensor_state.present_samples = sensor_state.present_samples.saturating_add(1);
                if sensor_state.present_samples >= TRANSITION_SAMPLE_COUNT {
                    sensor_state.present = true;
                    sensor_state.present_samples = 0;
                    appeared.push(name.clone());
                }
            }
            continue;
        }

        sensor_state.present_samples = 0;
        sensor_state.missing_samples = sensor_state.missing_samples.saturating_add(1);
        if sensor_state.missing_samples >= TRANSITION_SAMPLE_COUNT && sensor_state.present {
            sensor_state.present = false;
            sensor_state.missing_samples = TRANSITION_SAMPLE_COUNT;
            disappeared.push(sensor_state.name.clone());
        }
    }

    for (id, name) in &current {
        state
            .states
            .entry(id.clone())
            .or_insert_with(|| SensorPresenceState {
                name: name.clone(),
                present: false,
                present_samples: 1,
                missing_samples: 0,
            });
    }

    state.states.retain(|_, sensor_state| {
        sensor_state.present || sensor_state.missing_samples <= STALE_SAMPLE_COUNT
    });

    (
        state,
        SensorPresenceChange {
            appeared,
            disappeared,
        },
    )
}

fn stabilize_initial_inventory(
    state: &mut SensorPresencePolicyState,
    current: BTreeMap<String, String>,
) {
    let stable = state.candidate_inventory.as_ref().is_some_and(|previous| {
        inventories_are_stable(
            previous.len(),
            current.len(),
            overlap_count(previous, &current),
        )
    });

    state.stable_snapshots = if stable {
        state.stable_snapshots.saturating_add(1)
    } else {
        1
    };
    state.candidate_inventory = Some(current.clone());

    if state.stable_snapshots < STABLE_SNAPSHOT_COUNT {
        return;
    }

    state.states = current
        .into_iter()
        .map(|(id, name)| {
            (
                id,
                SensorPresenceState {
                    name,
                    present: true,
                    present_samples: 0,
                    missing_samples: 0,
                },
            )
        })
        .collect();
    state.initialized = true;
    state.candidate_inventory = None;
}

fn overlap_count(previous: &BTreeMap<String, String>, current: &BTreeMap<String, String>) -> usize {
    previous
        .keys()
        .filter(|id| current.contains_key(*id))
        .count()
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct AlertMeasurement {
    pub(crate) id: String,
    pub(crate) name: String,
    pub(crate) name_key: Option<String>,
    pub(crate) value: f64,
    pub(crate) warning_threshold: f64,
    pub(crate) critical_threshold: f64,
    pub(crate) unit: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct ActiveAlert {
    pub(crate) measurement: AlertMeasurement,
    pub(crate) level: i32,
    pub(crate) started_at_ticks: i64,
    pub(crate) missing_samples: u32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct AlertPolicyState {
    pub(crate) schema_version: u32,
    pub(crate) active: BTreeMap<String, ActiveAlert>,
}

impl Default for AlertPolicyState {
    fn default() -> Self {
        Self {
            schema_version: STATE_VERSION,
            active: BTreeMap::new(),
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct AlertEvent {
    pub(crate) transition: i32,
    pub(crate) sensor_name: String,
    pub(crate) sensor_name_key: Option<String>,
    pub(crate) severity_level: i32,
    pub(crate) previous_severity_level: i32,
    pub(crate) value: f64,
    pub(crate) threshold: f64,
    pub(crate) unit: String,
    pub(crate) duration_ticks: i64,
}

#[derive(Debug, Clone)]
pub(crate) struct AlertPolicyResult {
    pub(crate) state: AlertPolicyState,
    pub(crate) events: Vec<AlertEvent>,
}

pub(crate) fn observe_alerts(
    mut state: AlertPolicyState,
    measurements: Vec<AlertMeasurement>,
    timestamp_ticks: i64,
) -> AlertPolicyResult {
    let current = measurements
        .into_iter()
        .map(|measurement| (measurement.id.clone(), measurement))
        .collect::<BTreeMap<_, _>>();
    let mut events = Vec::new();

    for (id, measurement) in &current {
        let level = classify_alert(
            measurement.value,
            measurement.warning_threshold,
            measurement.critical_threshold,
        ) as i32;

        let Some(active) = state.active.get(id).cloned() else {
            if level == AlertLevel::Normal as i32 {
                continue;
            }
            state.active.insert(
                id.clone(),
                ActiveAlert {
                    measurement: measurement.clone(),
                    level,
                    started_at_ticks: timestamp_ticks,
                    missing_samples: 0,
                },
            );
            events.push(create_alert_event(
                0,
                measurement,
                level,
                AlertLevel::Normal as i32,
                0,
            ));
            continue;
        };

        if level == AlertLevel::Normal as i32 {
            events.push(create_alert_event(
                2,
                &active.measurement,
                AlertLevel::Normal as i32,
                active.level,
                duration_ticks(timestamp_ticks, active.started_at_ticks),
            ));
            state.active.remove(id);
            continue;
        }

        if level != active.level {
            events.push(create_alert_event(
                1,
                measurement,
                level,
                active.level,
                duration_ticks(timestamp_ticks, active.started_at_ticks),
            ));
        }

        state.active.insert(
            id.clone(),
            ActiveAlert {
                measurement: measurement.clone(),
                level,
                started_at_ticks: active.started_at_ticks,
                missing_samples: 0,
            },
        );
    }

    let mut recovered_ids = Vec::new();
    for (id, active) in &mut state.active {
        if current.contains_key(id) {
            continue;
        }
        active.missing_samples = active.missing_samples.saturating_add(1);
        if active.missing_samples >= ALERT_MISSING_SAMPLE_LIMIT {
            recovered_ids.push(id.clone());
        }
    }

    for id in recovered_ids {
        if let Some(active) = state.active.remove(&id) {
            events.push(create_alert_event(
                2,
                &active.measurement,
                AlertLevel::Normal as i32,
                active.level,
                duration_ticks(timestamp_ticks, active.started_at_ticks),
            ));
        }
    }

    AlertPolicyResult { state, events }
}

fn duration_ticks(timestamp_ticks: i64, started_at_ticks: i64) -> i64 {
    timestamp_ticks.saturating_sub(started_at_ticks).max(0)
}

fn create_alert_event(
    transition: i32,
    measurement: &AlertMeasurement,
    severity_level: i32,
    previous_severity_level: i32,
    duration_ticks: i64,
) -> AlertEvent {
    let threshold = if severity_level == AlertLevel::Critical as i32 {
        measurement.critical_threshold
    } else {
        measurement.warning_threshold
    };

    AlertEvent {
        transition,
        sensor_name: measurement.name.clone(),
        sensor_name_key: measurement.name_key.clone(),
        severity_level,
        previous_severity_level,
        value: measurement.value,
        threshold,
        unit: measurement.unit.clone(),
        duration_ticks,
    }
}

#[cfg(test)]
mod tests {
    use super::{
        classify_alert, inventories_are_stable, observe_alerts, observe_sensor_presence,
        AlertLevel, AlertMeasurement, AlertPolicyState, SensorDescriptor,
        SensorPresencePolicyState,
    };

    #[test]
    fn alert_levels_use_inclusive_warning_and_critical_limits() {
        assert_eq!(classify_alert(69.9, 70.0, 90.0), AlertLevel::Normal);
        assert_eq!(classify_alert(70.0, 70.0, 90.0), AlertLevel::Warning);
        assert_eq!(classify_alert(89.9, 70.0, 90.0), AlertLevel::Warning);
        assert_eq!(classify_alert(90.0, 70.0, 90.0), AlertLevel::Critical);
    }

    #[test]
    fn alert_classification_preserves_non_finite_comparison_behavior() {
        assert_eq!(classify_alert(f64::NAN, 70.0, 90.0), AlertLevel::Normal);
    }

    #[test]
    fn initial_inventory_requires_non_empty_overlap_and_count_tolerance() {
        assert!(!inventories_are_stable(0, 0, 0));
        assert!(inventories_are_stable(100, 100, 90));
        assert!(!inventories_are_stable(100, 100, 89));
        assert!(inventories_are_stable(100, 102, 92));
        assert!(!inventories_are_stable(100, 106, 95));
    }

    #[test]
    fn alert_tracker_emits_start_severity_change_and_recovery() {
        let first = observe_alerts(
            AlertPolicyState::default(),
            vec![measurement("cpu", 75.0)],
            10,
        );
        assert_eq!(first.events.len(), 1);
        assert_eq!(first.events[0].transition, 0);
        assert_eq!(first.events[0].severity_level, 1);

        let second = observe_alerts(first.state, vec![measurement("cpu", 90.0)], 25);
        assert_eq!(second.events.len(), 1);
        assert_eq!(second.events[0].transition, 1);
        assert_eq!(second.events[0].previous_severity_level, 1);
        assert_eq!(second.events[0].duration_ticks, 15);

        let recovered = observe_alerts(second.state, vec![measurement("cpu", 60.0)], 40);
        assert_eq!(recovered.events.len(), 1);
        assert_eq!(recovered.events[0].transition, 2);
        assert_eq!(recovered.events[0].value, 90.0);
        assert_eq!(recovered.events[0].duration_ticks, 30);
        assert!(recovered.state.active.is_empty());
    }

    #[test]
    fn alert_tracker_recovers_after_three_missing_samples() {
        let active = observe_alerts(
            AlertPolicyState::default(),
            vec![measurement("cpu", 75.0)],
            10,
        );
        let first_missing = observe_alerts(active.state, Vec::new(), 20);
        assert!(first_missing.events.is_empty());
        let second_missing = observe_alerts(first_missing.state, Vec::new(), 30);
        assert!(second_missing.events.is_empty());
        let recovered = observe_alerts(second_missing.state, Vec::new(), 40);
        assert_eq!(recovered.events.len(), 1);
        assert_eq!(recovered.events[0].transition, 2);
    }

    #[test]
    fn sensor_presence_requires_stable_start_and_three_sample_transitions() {
        let sensors = vec![SensorDescriptor {
            id: "cpu/temp".to_owned(),
            name: "CPU / Temperature".to_owned(),
        }];
        let first = observe_sensor_presence(SensorPresencePolicyState::default(), &sensors);
        assert!(!first.0.initialized);
        let second = observe_sensor_presence(first.0, &sensors);
        assert!(second.0.initialized);
        assert!(second.1.appeared.is_empty());

        let missing_one = observe_sensor_presence(second.0, &[]);
        let missing_two = observe_sensor_presence(missing_one.0, &[]);
        let missing_three = observe_sensor_presence(missing_two.0, &[]);
        assert_eq!(missing_three.1.disappeared, ["CPU / Temperature"]);

        let appeared_one = observe_sensor_presence(missing_three.0, &sensors);
        let appeared_two = observe_sensor_presence(appeared_one.0, &sensors);
        let appeared_three = observe_sensor_presence(appeared_two.0, &sensors);
        assert_eq!(appeared_three.1.appeared, ["CPU / Temperature"]);
    }

    fn measurement(id: &str, value: f64) -> AlertMeasurement {
        AlertMeasurement {
            id: format!("metric:{id}"),
            name: "CPU load".to_owned(),
            name_key: Some("log.metric.cpu_load".to_owned()),
            value,
            warning_threshold: 70.0,
            critical_threshold: 90.0,
            unit: "%".to_owned(),
        }
    }
}
