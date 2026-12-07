#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub enum VerdictSeverity {
    Good = 0,
    Attention = 1,
    Bad = 2,
    Info = 3,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub(crate) enum StorageSpeedCategory {
    BelowSata = 0,
    Sata = 1,
    Nvme = 2,
}

pub(crate) fn cpu_temperature(value: f64) -> VerdictSeverity {
    classify_temperature(value, 75.0, 88.0)
}

pub(crate) fn gpu_temperature(value: f64) -> VerdictSeverity {
    classify_temperature(value, 75.0, 83.0)
}

pub(crate) fn storage_temperature(value: f64) -> VerdictSeverity {
    classify_temperature(value, 55.0, 70.0)
}

pub(crate) fn storage_read_speed(read_megabytes_per_second: f64) -> VerdictSeverity {
    if read_megabytes_per_second >= 300.0 {
        VerdictSeverity::Good
    } else if read_megabytes_per_second > 0.0 {
        VerdictSeverity::Attention
    } else {
        VerdictSeverity::Info
    }
}

pub(crate) fn storage_speed_category(read_megabytes_per_second: f64) -> StorageSpeedCategory {
    if read_megabytes_per_second >= 600.0 {
        StorageSpeedCategory::Nvme
    } else if read_megabytes_per_second >= 300.0 {
        StorageSpeedCategory::Sata
    } else {
        StorageSpeedCategory::BelowSata
    }
}

pub(crate) fn motherboard_temperature(value: f64) -> VerdictSeverity {
    classify_temperature(value, 60.0, 75.0)
}

pub(crate) fn bios_update_recommended(years_since_release: f64) -> bool {
    years_since_release > 3.0
}

pub(crate) fn hotspot_delta(delta: f64) -> VerdictSeverity {
    if delta > 20.0 {
        VerdictSeverity::Attention
    } else {
        VerdictSeverity::Good
    }
}

pub(crate) fn cpu_may_throttle(idle_clock: f64, load_clock: f64) -> bool {
    idle_clock > 0.0 && load_clock > 0.0 && load_clock < idle_clock * 0.92
}

pub(crate) fn combined_cooling_delta_exceeded(isolated: f64, combined: f64) -> bool {
    combined - isolated > 8.0
}

pub(crate) fn fan_stopped_during_load(idle_rpm: f64, load_rpm: f64) -> bool {
    idle_rpm > 30.0 && load_rpm <= 30.0
}

pub(crate) fn fan_has_sufficient_speed(maximum_rpm: f64) -> bool {
    maximum_rpm > 300.0
}

pub(crate) fn voltage_out_of_range(value: f64, minimum: f64, maximum: f64) -> bool {
    value < minimum || value > maximum
}

pub(crate) fn score(attention_count: i32, bad_count: i32) -> i32 {
    let value = 100_i64 - i64::from(attention_count) * 12 - i64::from(bad_count) * 30;
    value.clamp(0, 100) as i32
}

fn classify_temperature(value: f64, attention_limit: f64, bad_limit: f64) -> VerdictSeverity {
    if value < attention_limit {
        VerdictSeverity::Good
    } else if value < bad_limit {
        VerdictSeverity::Attention
    } else {
        VerdictSeverity::Bad
    }
}

#[cfg(test)]
mod tests {
    use super::{
        bios_update_recommended, combined_cooling_delta_exceeded, cpu_may_throttle,
        cpu_temperature, fan_has_sufficient_speed, fan_stopped_during_load, gpu_temperature,
        hotspot_delta, motherboard_temperature, score, storage_read_speed, storage_speed_category,
        storage_temperature, voltage_out_of_range, StorageSpeedCategory, VerdictSeverity,
    };

    #[test]
    fn cpu_temperature_uses_inclusive_warning_and_critical_boundaries() {
        assert_eq!(cpu_temperature(74.9), VerdictSeverity::Good);
        assert_eq!(cpu_temperature(75.0), VerdictSeverity::Attention);
        assert_eq!(cpu_temperature(88.0), VerdictSeverity::Bad);
        assert_eq!(cpu_temperature(f64::NAN), VerdictSeverity::Bad);
    }

    #[test]
    fn gpu_temperature_preserves_thermal_thresholds() {
        assert_eq!(gpu_temperature(74.9), VerdictSeverity::Good);
        assert_eq!(gpu_temperature(75.0), VerdictSeverity::Attention);
        assert_eq!(gpu_temperature(83.0), VerdictSeverity::Bad);
    }

    #[test]
    fn storage_temperature_preserves_thermal_thresholds() {
        assert_eq!(storage_temperature(54.9), VerdictSeverity::Good);
        assert_eq!(storage_temperature(55.0), VerdictSeverity::Attention);
        assert_eq!(storage_temperature(70.0), VerdictSeverity::Bad);
    }

    #[test]
    fn storage_read_speed_preserves_inclusive_threshold_and_no_data_behavior() {
        assert_eq!(storage_read_speed(600.0), VerdictSeverity::Good);
        assert_eq!(storage_read_speed(300.0), VerdictSeverity::Good);
        assert_eq!(storage_read_speed(299.9), VerdictSeverity::Attention);
        assert_eq!(storage_read_speed(0.0), VerdictSeverity::Info);
        assert_eq!(storage_read_speed(-1.0), VerdictSeverity::Info);
        assert_eq!(storage_read_speed(f64::NAN), VerdictSeverity::Info);
    }

    #[test]
    fn storage_speed_category_preserves_nvme_and_sata_thresholds() {
        assert_eq!(storage_speed_category(600.0), StorageSpeedCategory::Nvme);
        assert_eq!(storage_speed_category(599.9), StorageSpeedCategory::Sata);
        assert_eq!(storage_speed_category(300.0), StorageSpeedCategory::Sata);
        assert_eq!(
            storage_speed_category(299.9),
            StorageSpeedCategory::BelowSata
        );
        assert_eq!(
            storage_speed_category(f64::NAN),
            StorageSpeedCategory::BelowSata
        );
    }

    #[test]
    fn motherboard_temperature_preserves_thermal_thresholds() {
        assert_eq!(motherboard_temperature(59.9), VerdictSeverity::Good);
        assert_eq!(motherboard_temperature(60.0), VerdictSeverity::Attention);
        assert_eq!(motherboard_temperature(75.0), VerdictSeverity::Bad);
    }

    #[test]
    fn bios_update_recommendation_starts_after_three_years() {
        assert!(!bios_update_recommended(3.0));
        assert!(bios_update_recommended(3.01));
        assert!(!bios_update_recommended(f64::NAN));
    }

    #[test]
    fn hotspot_delta_flags_only_values_above_twenty_degrees() {
        assert_eq!(hotspot_delta(20.0), VerdictSeverity::Good);
        assert_eq!(hotspot_delta(20.1), VerdictSeverity::Attention);
        assert_eq!(hotspot_delta(f64::NAN), VerdictSeverity::Good);
    }

    #[test]
    fn cpu_throttling_requires_positive_clocks_and_a_drop_over_eight_percent() {
        assert!(cpu_may_throttle(1_000.0, 919.0));
        assert!(!cpu_may_throttle(1_000.0, 920.0));
        assert!(!cpu_may_throttle(0.0, 100.0));
        assert!(!cpu_may_throttle(f64::NAN, 100.0));
    }

    #[test]
    fn combined_cooling_delta_requires_more_than_eight_degrees() {
        assert!(!combined_cooling_delta_exceeded(70.0, 78.0));
        assert!(combined_cooling_delta_exceeded(70.0, 78.1));
        assert!(!combined_cooling_delta_exceeded(70.0, f64::NAN));
    }

    #[test]
    fn fan_stall_detection_preserves_idle_and_load_boundaries() {
        assert!(!fan_stopped_during_load(30.0, 0.0));
        assert!(fan_stopped_during_load(30.1, 30.0));
        assert!(!fan_stopped_during_load(31.0, 30.1));
        assert!(!fan_stopped_during_load(f64::NAN, 0.0));
    }

    #[test]
    fn sufficient_fan_speed_requires_more_than_three_hundred_rpm() {
        assert!(!fan_has_sufficient_speed(300.0));
        assert!(fan_has_sufficient_speed(300.1));
        assert!(!fan_has_sufficient_speed(f64::NAN));
    }

    #[test]
    fn voltage_range_check_preserves_inclusive_boundaries_and_nan_behavior() {
        assert!(!voltage_out_of_range(11.4, 11.4, 12.6));
        assert!(voltage_out_of_range(11.39, 11.4, 12.6));
        assert!(!voltage_out_of_range(12.6, 11.4, 12.6));
        assert!(voltage_out_of_range(12.61, 11.4, 12.6));
        assert!(!voltage_out_of_range(f64::NAN, 11.4, 12.6));
    }

    #[test]
    fn score_weights_verdicts_and_clamps_to_zero_and_one_hundred() {
        assert_eq!(score(0, 0), 100);
        assert_eq!(score(1, 1), 58);
        assert_eq!(score(100, 0), 0);
        assert_eq!(score(-1, 0), 100);
    }
}
