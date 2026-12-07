use crate::domain::stress_policy::{
    has_time_for, is_over_limit, observe_thermals, should_continue, CPU_LIMIT_CELSIUS,
    GPU_LIMIT_CELSIUS,
};

#[no_mangle]
pub extern "C" fn pcmonitor_stress_policy_v1_should_continue(
    aborted: i32,
    cancellation_requested: i32,
    has_deadline: i32,
    now_ticks: i64,
    deadline_ticks: i64,
) -> i32 {
    i32::from(should_continue(
        aborted != 0,
        cancellation_requested != 0,
        now_ticks,
        (has_deadline != 0).then_some(deadline_ticks),
    ))
}

#[no_mangle]
pub extern "C" fn pcmonitor_stress_policy_v1_has_time_for(
    aborted: i32,
    cancellation_requested: i32,
    has_deadline: i32,
    now_ticks: i64,
    deadline_ticks: i64,
    last_iteration_ticks: i64,
    stopwatch_frequency: i64,
) -> i32 {
    i32::from(has_time_for(
        aborted != 0,
        cancellation_requested != 0,
        now_ticks,
        (has_deadline != 0).then_some(deadline_ticks),
        last_iteration_ticks,
        stopwatch_frequency,
    ))
}

#[no_mangle]
pub extern "C" fn pcmonitor_stress_policy_v1_cpu_limit_celsius() -> f64 {
    CPU_LIMIT_CELSIUS
}

#[no_mangle]
pub extern "C" fn pcmonitor_stress_policy_v1_gpu_limit_celsius() -> f64 {
    GPU_LIMIT_CELSIUS
}

#[no_mangle]
pub extern "C" fn pcmonitor_stress_policy_v1_is_over_limit(
    cpu_present: i32,
    cpu_celsius: f64,
    gpu_present: i32,
    gpu_celsius: f64,
    fresh: i32,
) -> i32 {
    let cpu = (fresh != 0 && cpu_present != 0).then_some(cpu_celsius);
    let gpu = (fresh != 0 && gpu_present != 0).then_some(gpu_celsius);
    i32::from(is_over_limit(cpu, gpu))
}

#[no_mangle]
pub extern "C" fn pcmonitor_stress_policy_v1_observe_thermals(
    seen_mask: u32,
    cpu_present: i32,
    cpu_celsius: f64,
    gpu_present: i32,
    gpu_celsius: f64,
    fresh: i32,
) -> i32 {
    let cpu = (cpu_present != 0).then_some(cpu_celsius);
    let gpu = (gpu_present != 0).then_some(gpu_celsius);
    let decision = observe_thermals(seen_mask, cpu, gpu, fresh != 0);
    ((decision.seen_mask << 8) | decision.reason as u32) as i32
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_stress_policy_v1_cpu_limit_celsius, pcmonitor_stress_policy_v1_gpu_limit_celsius,
        pcmonitor_stress_policy_v1_has_time_for, pcmonitor_stress_policy_v1_is_over_limit,
        pcmonitor_stress_policy_v1_observe_thermals, pcmonitor_stress_policy_v1_should_continue,
    };

    #[test]
    fn should_continue_ffi_maps_cancellation_and_deadline() {
        assert_eq!(
            pcmonitor_stress_policy_v1_should_continue(0, 0, 0, 10, 0),
            1
        );
        assert_eq!(
            pcmonitor_stress_policy_v1_should_continue(0, 1, 0, 10, 0),
            0
        );
        assert_eq!(
            pcmonitor_stress_policy_v1_should_continue(0, 0, 1, 10, 10),
            0
        );
    }

    #[test]
    fn has_time_for_ffi_maps_estimated_iteration() {
        assert_eq!(
            pcmonitor_stress_policy_v1_has_time_for(0, 0, 1, 50, 151, 1_000_000, 1_000),
            1
        );
        assert_eq!(
            pcmonitor_stress_policy_v1_has_time_for(0, 0, 1, 50, 150, 1_000_000, 1_000),
            0
        );
    }

    #[test]
    fn temperature_limits_are_exported_from_domain_policy() {
        assert_eq!(pcmonitor_stress_policy_v1_cpu_limit_celsius(), 95.0);
        assert_eq!(pcmonitor_stress_policy_v1_gpu_limit_celsius(), 85.0);
    }

    #[test]
    fn is_over_limit_ffi_ignores_stale_readings() {
        assert_eq!(
            pcmonitor_stress_policy_v1_is_over_limit(1, 95.0, 0, 0.0, 1),
            1
        );
        assert_eq!(
            pcmonitor_stress_policy_v1_is_over_limit(1, 95.0, 0, 0.0, 0),
            0
        );
    }

    #[test]
    fn observe_thermals_ffi_packs_reason_and_sensor_state() {
        let packed = pcmonitor_stress_policy_v1_observe_thermals(0, 1, 70.0, 1, 60.0, 1);
        assert_eq!(packed, 3 << 8);
        let stopped = pcmonitor_stress_policy_v1_observe_thermals(3, 1, 70.0, 0, 0.0, 1);
        assert_eq!(stopped, (3 << 8) | 2);
    }
}
