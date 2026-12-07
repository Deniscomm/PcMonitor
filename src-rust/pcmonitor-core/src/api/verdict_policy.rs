use crate::domain::verdict_policy::{
    bios_update_recommended, combined_cooling_delta_exceeded, cpu_may_throttle, cpu_temperature,
    fan_has_sufficient_speed, fan_stopped_during_load, gpu_temperature, hotspot_delta,
    motherboard_temperature, score, storage_read_speed, storage_speed_category,
    storage_temperature, voltage_out_of_range,
};

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_cpu_temperature(value: f64) -> i32 {
    cpu_temperature(value) as i32
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_gpu_temperature(value: f64) -> i32 {
    gpu_temperature(value) as i32
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_storage_temperature(value: f64) -> i32 {
    storage_temperature(value) as i32
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_storage_read_speed(
    read_megabytes_per_second: f64,
) -> i32 {
    storage_read_speed(read_megabytes_per_second) as i32
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_storage_speed_category(
    read_megabytes_per_second: f64,
) -> i32 {
    storage_speed_category(read_megabytes_per_second) as i32
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_motherboard_temperature(value: f64) -> i32 {
    motherboard_temperature(value) as i32
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_bios_update_recommended(
    years_since_release: f64,
) -> i32 {
    i32::from(bios_update_recommended(years_since_release))
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_hotspot_delta(delta: f64) -> i32 {
    hotspot_delta(delta) as i32
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_cpu_may_throttle(
    idle_clock: f64,
    load_clock: f64,
) -> i32 {
    i32::from(cpu_may_throttle(idle_clock, load_clock))
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_combined_cooling_delta_exceeded(
    isolated_temperature: f64,
    combined_temperature: f64,
) -> i32 {
    i32::from(combined_cooling_delta_exceeded(
        isolated_temperature,
        combined_temperature,
    ))
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_fan_stopped_during_load(
    idle_rpm: f64,
    load_rpm: f64,
) -> i32 {
    i32::from(fan_stopped_during_load(idle_rpm, load_rpm))
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_fan_has_sufficient_speed(maximum_rpm: f64) -> i32 {
    i32::from(fan_has_sufficient_speed(maximum_rpm))
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_voltage_out_of_range(
    value: f64,
    minimum: f64,
    maximum: f64,
) -> i32 {
    i32::from(voltage_out_of_range(value, minimum, maximum))
}

#[no_mangle]
pub extern "C" fn pcmonitor_verdict_policy_v1_score(attention_count: i32, bad_count: i32) -> i32 {
    score(attention_count, bad_count)
}

#[cfg(test)]
mod tests {
    use super::{
        pcmonitor_verdict_policy_v1_bios_update_recommended,
        pcmonitor_verdict_policy_v1_combined_cooling_delta_exceeded,
        pcmonitor_verdict_policy_v1_cpu_may_throttle, pcmonitor_verdict_policy_v1_cpu_temperature,
        pcmonitor_verdict_policy_v1_fan_has_sufficient_speed,
        pcmonitor_verdict_policy_v1_fan_stopped_during_load,
        pcmonitor_verdict_policy_v1_gpu_temperature, pcmonitor_verdict_policy_v1_hotspot_delta,
        pcmonitor_verdict_policy_v1_motherboard_temperature, pcmonitor_verdict_policy_v1_score,
        pcmonitor_verdict_policy_v1_storage_read_speed,
        pcmonitor_verdict_policy_v1_storage_speed_category,
        pcmonitor_verdict_policy_v1_storage_temperature,
        pcmonitor_verdict_policy_v1_voltage_out_of_range,
    };

    #[test]
    fn temperature_endpoints_map_domain_severity_to_c_abi_values() {
        assert_eq!(pcmonitor_verdict_policy_v1_cpu_temperature(75.0), 1);
        assert_eq!(pcmonitor_verdict_policy_v1_gpu_temperature(83.0), 2);
        assert_eq!(pcmonitor_verdict_policy_v1_storage_temperature(55.0), 1);
        assert_eq!(pcmonitor_verdict_policy_v1_motherboard_temperature(60.0), 1);
    }

    #[test]
    fn bios_update_endpoint_preserves_strict_three_year_threshold() {
        assert_eq!(pcmonitor_verdict_policy_v1_bios_update_recommended(3.0), 0);
        assert_eq!(pcmonitor_verdict_policy_v1_bios_update_recommended(3.01), 1);
        assert_eq!(
            pcmonitor_verdict_policy_v1_bios_update_recommended(f64::NAN),
            0
        );
    }

    #[test]
    fn storage_read_speed_endpoint_exports_verdict_level_values() {
        assert_eq!(pcmonitor_verdict_policy_v1_storage_read_speed(300.0), 0);
        assert_eq!(pcmonitor_verdict_policy_v1_storage_read_speed(299.9), 1);
        assert_eq!(pcmonitor_verdict_policy_v1_storage_read_speed(0.0), 3);
        assert_eq!(pcmonitor_verdict_policy_v1_storage_read_speed(f64::NAN), 3);
    }

    #[test]
    fn storage_speed_category_endpoint_exports_nvme_sata_and_low_speed_values() {
        assert_eq!(pcmonitor_verdict_policy_v1_storage_speed_category(600.0), 2);
        assert_eq!(pcmonitor_verdict_policy_v1_storage_speed_category(300.0), 1);
        assert_eq!(pcmonitor_verdict_policy_v1_storage_speed_category(299.9), 0);
        assert_eq!(
            pcmonitor_verdict_policy_v1_storage_speed_category(f64::NAN),
            0
        );
    }

    #[test]
    fn hotspot_endpoint_exports_attention_severity() {
        assert_eq!(pcmonitor_verdict_policy_v1_hotspot_delta(20.0), 0);
        assert_eq!(pcmonitor_verdict_policy_v1_hotspot_delta(21.0), 1);
    }

    #[test]
    fn cpu_throttling_endpoint_exports_the_clock_drop_decision() {
        assert_eq!(
            pcmonitor_verdict_policy_v1_cpu_may_throttle(1_000.0, 919.0),
            1
        );
        assert_eq!(
            pcmonitor_verdict_policy_v1_cpu_may_throttle(1_000.0, 920.0),
            0
        );
    }

    #[test]
    fn combined_cooling_endpoint_exports_the_temperature_delta_decision() {
        assert_eq!(
            pcmonitor_verdict_policy_v1_combined_cooling_delta_exceeded(70.0, 78.0),
            0
        );
        assert_eq!(
            pcmonitor_verdict_policy_v1_combined_cooling_delta_exceeded(70.0, 78.1),
            1
        );
    }

    #[test]
    fn fan_endpoints_export_the_threshold_decisions() {
        assert_eq!(
            pcmonitor_verdict_policy_v1_fan_stopped_during_load(30.1, 30.0),
            1
        );
        assert_eq!(
            pcmonitor_verdict_policy_v1_fan_stopped_during_load(30.0, 0.0),
            0
        );
        assert_eq!(
            pcmonitor_verdict_policy_v1_fan_has_sufficient_speed(300.0),
            0
        );
        assert_eq!(
            pcmonitor_verdict_policy_v1_fan_has_sufficient_speed(300.1),
            1
        );
    }

    #[test]
    fn voltage_endpoint_exports_out_of_range_decision() {
        assert_eq!(
            pcmonitor_verdict_policy_v1_voltage_out_of_range(11.4, 11.4, 12.6),
            0
        );
        assert_eq!(
            pcmonitor_verdict_policy_v1_voltage_out_of_range(11.39, 11.4, 12.6),
            1
        );
        assert_eq!(
            pcmonitor_verdict_policy_v1_voltage_out_of_range(f64::NAN, 11.4, 12.6),
            0
        );
    }

    #[test]
    fn score_endpoint_returns_bounded_result() {
        assert_eq!(pcmonitor_verdict_policy_v1_score(1, 1), 58);
        assert_eq!(pcmonitor_verdict_policy_v1_score(0, 0), 100);
    }
}
