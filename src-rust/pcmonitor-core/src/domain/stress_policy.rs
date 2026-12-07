const TIME_SPAN_TICKS_PER_SECOND: f64 = 10_000_000.0;
pub(crate) const CPU_LIMIT_CELSIUS: f64 = 95.0;
pub(crate) const GPU_LIMIT_CELSIUS: f64 = 85.0;
const CPU_SEEN: u32 = 1;
const GPU_SEEN: u32 = 2;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub(crate) enum ThermalStopReason {
    Continue = 0,
    TemperatureLimit = 1,
    SensorUnavailable = 2,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) struct ThermalDecision {
    pub(crate) reason: ThermalStopReason,
    pub(crate) seen_mask: u32,
}

pub(crate) fn should_continue(
    aborted: bool,
    cancellation_requested: bool,
    now_ticks: i64,
    deadline_ticks: Option<i64>,
) -> bool {
    !aborted
        && !cancellation_requested
        && deadline_ticks.map_or(true, |deadline| now_ticks < deadline)
}

pub(crate) fn has_time_for(
    aborted: bool,
    cancellation_requested: bool,
    now_ticks: i64,
    deadline_ticks: Option<i64>,
    last_iteration_ticks: i64,
    stopwatch_frequency: i64,
) -> bool {
    if aborted || cancellation_requested {
        return false;
    }

    let Some(deadline) = deadline_ticks else {
        return true;
    };
    if stopwatch_frequency <= 0 {
        return false;
    }

    let estimate = ((last_iteration_ticks as f64 / TIME_SPAN_TICKS_PER_SECOND)
        * stopwatch_frequency as f64) as i64;
    let minimum_estimate = stopwatch_frequency / 2_000;
    now_ticks.saturating_add(estimate.max(minimum_estimate)) < deadline
}

pub(crate) fn is_over_limit(cpu: Option<f64>, gpu: Option<f64>) -> bool {
    cpu.is_some_and(|temperature| temperature.is_finite() && temperature >= CPU_LIMIT_CELSIUS)
        || gpu
            .is_some_and(|temperature| temperature.is_finite() && temperature >= GPU_LIMIT_CELSIUS)
}

pub(crate) fn observe_thermals(
    seen_mask: u32,
    cpu: Option<f64>,
    gpu: Option<f64>,
    fresh: bool,
) -> ThermalDecision {
    let seen_mask = seen_mask & (CPU_SEEN | GPU_SEEN);
    let cpu = fresh
        .then_some(cpu)
        .flatten()
        .filter(|value| value.is_finite());
    let gpu = fresh
        .then_some(gpu)
        .flatten()
        .filter(|value| value.is_finite());

    let reason = if is_over_limit(cpu, gpu) {
        ThermalStopReason::TemperatureLimit
    } else if (seen_mask & CPU_SEEN != 0 && cpu.is_none())
        || (seen_mask & GPU_SEEN != 0 && gpu.is_none())
    {
        ThermalStopReason::SensorUnavailable
    } else {
        ThermalStopReason::Continue
    };

    let next_seen_mask = if reason == ThermalStopReason::Continue {
        seen_mask | (u32::from(cpu.is_some()) * CPU_SEEN) | (u32::from(gpu.is_some()) * GPU_SEEN)
    } else {
        seen_mask
    };

    ThermalDecision {
        reason,
        seen_mask: next_seen_mask,
    }
}

#[cfg(test)]
mod tests {
    use super::{
        has_time_for, is_over_limit, observe_thermals, should_continue, ThermalStopReason,
    };

    #[test]
    fn should_continue_stops_on_abort_cancellation_and_deadline() {
        assert!(!should_continue(true, false, 5, None));
        assert!(!should_continue(false, true, 5, None));
        assert!(should_continue(false, false, 5, None));
        assert!(should_continue(false, false, 5, Some(6)));
        assert!(!should_continue(false, false, 6, Some(6)));
    }

    #[test]
    fn has_time_for_respects_cancellation_and_iteration_estimate() {
        assert!(!has_time_for(true, false, 0, None, 0, 10_000_000));
        assert!(!has_time_for(false, true, 0, None, 0, 10_000_000));
        assert!(has_time_for(false, false, 0, None, 0, 10_000_000));
        assert!(has_time_for(false, false, 50, Some(151), 1_000_000, 1_000));
        assert!(!has_time_for(false, false, 50, Some(150), 1_000_000, 1_000));
        assert!(!has_time_for(false, false, 0, Some(1), 0, 0));
    }

    #[test]
    fn is_over_limit_uses_inclusive_cpu_and_gpu_thresholds() {
        assert!(!is_over_limit(Some(94.9), Some(84.9)));
        assert!(is_over_limit(Some(95.0), None));
        assert!(is_over_limit(None, Some(85.0)));
        assert!(!is_over_limit(Some(f64::NAN), Some(f64::INFINITY)));
    }

    #[test]
    fn observe_thermals_tracks_seen_sensors_and_stops_when_one_disappears() {
        let first = observe_thermals(0, Some(70.0), Some(60.0), true);
        assert_eq!(first.reason, ThermalStopReason::Continue);
        assert_eq!(first.seen_mask, 3);

        let missing = observe_thermals(first.seen_mask, Some(70.0), None, true);
        assert_eq!(missing.reason, ThermalStopReason::SensorUnavailable);
        assert_eq!(missing.seen_mask, first.seen_mask);

        let stale = observe_thermals(first.seen_mask, Some(70.0), Some(60.0), false);
        assert_eq!(stale.reason, ThermalStopReason::SensorUnavailable);
    }
}
