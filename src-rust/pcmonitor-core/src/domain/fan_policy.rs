#[derive(Debug, Clone, Copy, PartialEq)]
#[repr(C)]
pub struct FanCurvePoint {
    pub temperature: f64,
    pub percent: f64,
}

pub(crate) fn parse_curve(text: &str) -> Option<Vec<FanCurvePoint>> {
    let mut points = Vec::new();
    for part in text
        .split(';')
        .map(str::trim)
        .filter(|part| !part.is_empty())
    {
        let mut pair = part.split(':').map(str::trim);
        let temperature = pair.next()?.replace(',', ".").parse::<f64>().ok()?;
        let percent = pair.next()?.replace(',', ".").parse::<f64>().ok()?;
        if pair.next().is_some()
            || !temperature.is_finite()
            || !percent.is_finite()
            || !(0.0..=130.0).contains(&temperature)
            || !(0.0..=100.0).contains(&percent)
        {
            return None;
        }
        points.push(FanCurvePoint {
            temperature,
            percent,
        });
    }

    points.sort_by(|left, right| left.temperature.total_cmp(&right.temperature));
    if points.len() < 2
        || points
            .windows(2)
            .any(|pair| pair[0].temperature == pair[1].temperature)
    {
        return None;
    }
    Some(points)
}

pub(crate) fn interpolate(points: &[FanCurvePoint], temperature: f64) -> Option<f64> {
    if points.len() < 2 || !temperature.is_finite() {
        return None;
    }

    if points
        .iter()
        .any(|point| !point.temperature.is_finite() || !point.percent.is_finite())
        || points
            .windows(2)
            .any(|pair| pair[1].temperature <= pair[0].temperature)
    {
        return None;
    }

    if temperature <= points[0].temperature {
        return Some(points[0].percent);
    }

    for pair in points.windows(2) {
        let first = pair[0];
        let second = pair[1];
        if temperature <= second.temperature {
            return Some(
                first.percent
                    + (second.percent - first.percent) * (temperature - first.temperature)
                        / (second.temperature - first.temperature),
            );
        }
    }

    points.last().map(|point| point.percent)
}

pub(crate) fn clamp_output(
    desired: f64,
    minimum_percent: f64,
    maximum_percent: f64,
    allow_stop: bool,
) -> Option<f64> {
    if !desired.is_finite()
        || !minimum_percent.is_finite()
        || !maximum_percent.is_finite()
        || maximum_percent < minimum_percent
    {
        return None;
    }
    if allow_stop && desired <= 0.0 {
        return Some(0.0);
    }

    let floor = f64::max(if allow_stop { 0.0 } else { 20.0 }, minimum_percent);
    let ceiling = f64::max(if allow_stop { 0.0 } else { 20.0 }, maximum_percent);
    Some(desired.clamp(floor, ceiling))
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub(crate) enum FanMixMode {
    Minimum = 0,
    Average = 1,
    Maximum = 2,
}

pub(crate) fn combine_demands(first: f64, second: f64, mode: FanMixMode) -> Option<f64> {
    if !first.is_finite() || !second.is_finite() {
        return None;
    }
    Some(match mode {
        FanMixMode::Minimum => first.min(second),
        FanMixMode::Average => (first + second) / 2.0,
        FanMixMode::Maximum => first.max(second),
    })
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub(crate) enum FanProtectionReason {
    None = 0,
    CriticalTemperature = 1,
    TemperatureUnavailable = 2,
}

#[derive(Debug, Clone, Copy)]
pub(crate) struct FanProtectionInput {
    pub(crate) primary_temperature: Option<f64>,
    pub(crate) second_temperature: Option<f64>,
    pub(crate) cpu_temperature: Option<f64>,
    pub(crate) gpu_temperature: Option<f64>,
    pub(crate) critical_temperature: f64,
    pub(crate) snapshot_age_seconds: f64,
    pub(crate) is_mix: bool,
    pub(crate) is_manual: bool,
}

pub(crate) fn protection_reason(input: FanProtectionInput) -> FanProtectionReason {
    let critical = input
        .primary_temperature
        .is_some_and(|value| value >= input.critical_temperature)
        || input
            .second_temperature
            .is_some_and(|value| value >= input.critical_temperature)
        || input.cpu_temperature.is_some_and(|value| value >= 95.0)
        || input.gpu_temperature.is_some_and(|value| value >= 90.0);
    if critical {
        FanProtectionReason::CriticalTemperature
    } else if input.snapshot_age_seconds > 5.0
        || (!input.is_manual
            && (input.primary_temperature.is_none()
                || (input.is_mix && input.second_temperature.is_none())))
    {
        FanProtectionReason::TemperatureUnavailable
    } else {
        FanProtectionReason::None
    }
}

#[derive(Debug, Clone, Copy, PartialEq)]
#[repr(C)]
pub struct FanProfileNumbers {
    pub(crate) minimum_percent: f64,
    pub(crate) maximum_percent: f64,
    pub(crate) manual_percent: f64,
    pub(crate) low_temperature: f64,
    pub(crate) high_temperature: f64,
    pub(crate) critical_temperature: f64,
    pub(crate) hysteresis: f64,
    pub(crate) step_up_per_second: f64,
    pub(crate) step_down_per_second: f64,
    pub(crate) down_delay_seconds: f64,
}

pub(crate) fn normalize_profile_numbers(mut profile: FanProfileNumbers) -> FanProfileNumbers {
    profile.minimum_percent = finite_clamp(profile.minimum_percent, 0.0, 100.0, 30.0);
    profile.maximum_percent = finite_clamp(
        profile.maximum_percent,
        profile.minimum_percent,
        100.0,
        100.0,
    );
    profile.manual_percent = finite_clamp(profile.manual_percent, 0.0, 100.0, 50.0);
    profile.low_temperature = finite_clamp(profile.low_temperature, 0.0, 95.0, 35.0);
    profile.high_temperature = finite_clamp(
        profile.high_temperature,
        profile.low_temperature + 1.0,
        120.0,
        80.0,
    );
    profile.critical_temperature = finite_clamp(profile.critical_temperature, 60.0, 100.0, 90.0);
    profile.hysteresis = finite_clamp(profile.hysteresis, 0.0, 15.0, 2.0);
    profile.step_up_per_second = finite_clamp(profile.step_up_per_second, 1.0, 100.0, 25.0);
    profile.step_down_per_second = finite_clamp(profile.step_down_per_second, 1.0, 100.0, 8.0);
    profile.down_delay_seconds = finite_clamp(profile.down_delay_seconds, 0.0, 60.0, 3.0);
    profile
}

fn finite_clamp(value: f64, minimum: f64, maximum: f64, fallback: f64) -> f64 {
    if value.is_finite() {
        value.clamp(minimum, maximum)
    } else {
        fallback
    }
}

pub(crate) fn demand(
    temperature: f64,
    minimum_percent: f64,
    maximum_percent: f64,
    low_temperature: f64,
    high_temperature: f64,
    allow_stop: bool,
    curve_points: Option<&[FanCurvePoint]>,
) -> Option<f64> {
    let desired = if let Some(points) = curve_points {
        interpolate(points, temperature)?
    } else {
        if !temperature.is_finite()
            || !low_temperature.is_finite()
            || !high_temperature.is_finite()
            || high_temperature <= low_temperature
        {
            return None;
        }
        let position = ((temperature - low_temperature) / (high_temperature - low_temperature))
            .clamp(0.0, 1.0);
        minimum_percent + (maximum_percent - minimum_percent) * position
    };

    clamp_output(desired, minimum_percent, maximum_percent, allow_stop)
}

pub(crate) fn apply_hysteresis(
    temperature: f64,
    previous_temperature: Option<f64>,
    hysteresis: f64,
) -> Option<f64> {
    if !temperature.is_finite()
        || !hysteresis.is_finite()
        || previous_temperature.is_some_and(|value| !value.is_finite())
    {
        return None;
    }

    match previous_temperature {
        Some(previous) if temperature < previous && previous - temperature < hysteresis => {
            Some(previous)
        }
        _ => Some(temperature),
    }
}

#[derive(Debug, Clone, Copy)]
pub(crate) struct FanRateLimitInput {
    pub(crate) desired: f64,
    pub(crate) last_percent: f64,
    pub(crate) elapsed_seconds: f64,
    pub(crate) is_falling: bool,
    pub(crate) falling_seconds: f64,
    pub(crate) down_delay_seconds: f64,
    pub(crate) step_up_per_second: f64,
    pub(crate) step_down_per_second: f64,
}

pub(crate) fn limit_change(input: FanRateLimitInput) -> Option<f64> {
    let FanRateLimitInput {
        desired,
        last_percent,
        elapsed_seconds,
        is_falling,
        falling_seconds,
        down_delay_seconds,
        step_up_per_second,
        step_down_per_second,
    } = input;
    if ![
        desired,
        last_percent,
        elapsed_seconds,
        falling_seconds,
        down_delay_seconds,
        step_up_per_second,
        step_down_per_second,
    ]
    .into_iter()
    .all(f64::is_finite)
    {
        return None;
    }

    if is_falling {
        return Some(if falling_seconds < down_delay_seconds {
            last_percent
        } else {
            f64::max(
                desired,
                last_percent - step_down_per_second * elapsed_seconds,
            )
        });
    }

    Some(f64::min(
        desired,
        last_percent + step_up_per_second * elapsed_seconds,
    ))
}

#[cfg(test)]
mod tests {
    use super::{
        apply_hysteresis, clamp_output, combine_demands, demand, interpolate, limit_change,
        normalize_profile_numbers, parse_curve, protection_reason, FanCurvePoint, FanMixMode,
        FanProfileNumbers, FanProtectionInput, FanProtectionReason, FanRateLimitInput,
    };

    #[test]
    fn curve_parser_matches_delimiters_decimal_comma_and_sorting() {
        let points = parse_curve(" 60:60 ; 30:30;; 45:40 ").expect("valid curve");
        assert_eq!(
            points,
            vec![
                FanCurvePoint {
                    temperature: 30.0,
                    percent: 30.0,
                },
                FanCurvePoint {
                    temperature: 45.0,
                    percent: 40.0,
                },
                FanCurvePoint {
                    temperature: 60.0,
                    percent: 60.0,
                },
            ]
        );
        let decimal_comma = parse_curve("30,5:40,5;60:80").expect("decimal comma");
        assert_eq!(decimal_comma[0].temperature, 30.5);
        assert_eq!(decimal_comma[0].percent, 40.5);
    }

    #[test]
    fn curve_parser_rejects_invalid_duplicates_and_out_of_range_values() {
        for text in [
            "",
            "30:30",
            "30:30;30:40",
            "-1:20;40:60",
            "30:101;50:60",
            "1:2:3;4:5",
        ] {
            assert!(parse_curve(text).is_none(), "accepted {text:?}");
        }
    }

    #[test]
    fn interpolation_clamps_endpoints_and_interpolates_segments() {
        let points = [
            FanCurvePoint {
                temperature: 30.0,
                percent: 20.0,
            },
            FanCurvePoint {
                temperature: 50.0,
                percent: 60.0,
            },
            FanCurvePoint {
                temperature: 70.0,
                percent: 100.0,
            },
        ];
        assert_eq!(interpolate(&points, 20.0), Some(20.0));
        assert_eq!(interpolate(&points, 40.0), Some(40.0));
        assert_eq!(interpolate(&points, 80.0), Some(100.0));
    }

    #[test]
    fn interpolation_rejects_non_finite_or_non_monotonic_input() {
        let duplicate = [
            FanCurvePoint {
                temperature: 30.0,
                percent: 20.0,
            },
            FanCurvePoint {
                temperature: 30.0,
                percent: 60.0,
            },
        ];
        assert_eq!(interpolate(&duplicate, 40.0), None);
        assert_eq!(interpolate(&duplicate, f64::NAN), None);
        assert_eq!(interpolate(&[], 40.0), None);
    }

    #[test]
    fn linear_demand_and_clamp_match_profile_limits() {
        assert_eq!(
            demand(57.5, 30.0, 90.0, 35.0, 80.0, false, None),
            Some(60.0)
        );
        assert_eq!(
            demand(20.0, 30.0, 90.0, 35.0, 80.0, false, None),
            Some(30.0)
        );
        assert_eq!(clamp_output(10.0, 0.0, 100.0, false), Some(20.0));
        assert_eq!(clamp_output(110.0, 0.0, 100.0, true), Some(100.0));
    }

    #[test]
    fn zero_rpm_requires_explicit_opt_in() {
        assert_eq!(clamp_output(0.0, 0.0, 100.0, true), Some(0.0));
        assert_eq!(clamp_output(0.0, 0.0, 100.0, false), Some(20.0));
    }

    #[test]
    fn combined_demands_follow_selected_mix_mode() {
        assert_eq!(combine_demands(30.0, 70.0, FanMixMode::Minimum), Some(30.0));
        assert_eq!(combine_demands(30.0, 70.0, FanMixMode::Average), Some(50.0));
        assert_eq!(combine_demands(30.0, 70.0, FanMixMode::Maximum), Some(70.0));
        assert_eq!(combine_demands(f64::NAN, 70.0, FanMixMode::Maximum), None);
    }

    #[test]
    fn protection_policy_preserves_critical_stale_and_missing_precedence() {
        let input = FanProtectionInput {
            primary_temperature: Some(90.0),
            second_temperature: None,
            cpu_temperature: None,
            gpu_temperature: None,
            critical_temperature: 90.0,
            snapshot_age_seconds: 10.0,
            is_mix: true,
            is_manual: false,
        };
        assert_eq!(
            protection_reason(input),
            FanProtectionReason::CriticalTemperature
        );
        assert_eq!(
            protection_reason(FanProtectionInput {
                primary_temperature: Some(70.0),
                snapshot_age_seconds: 5.0,
                ..input
            }),
            FanProtectionReason::TemperatureUnavailable
        );
        assert_eq!(
            protection_reason(FanProtectionInput {
                primary_temperature: Some(70.0),
                second_temperature: Some(60.0),
                snapshot_age_seconds: 5.0,
                ..input
            }),
            FanProtectionReason::None
        );
    }

    #[test]
    fn manual_mode_only_skips_missing_sensor_protection() {
        let input = FanProtectionInput {
            primary_temperature: None,
            second_temperature: None,
            cpu_temperature: None,
            gpu_temperature: None,
            critical_temperature: 90.0,
            snapshot_age_seconds: 0.0,
            is_mix: false,
            is_manual: true,
        };
        assert_eq!(protection_reason(input), FanProtectionReason::None);
        assert_eq!(
            protection_reason(FanProtectionInput {
                cpu_temperature: Some(95.0),
                ..input
            }),
            FanProtectionReason::CriticalTemperature
        );
        assert_eq!(
            protection_reason(FanProtectionInput {
                snapshot_age_seconds: 5.01,
                ..input
            }),
            FanProtectionReason::TemperatureUnavailable
        );
    }

    #[test]
    fn profile_normalization_preserves_clamps_defaults_and_dependent_bounds() {
        let normalized = normalize_profile_numbers(FanProfileNumbers {
            minimum_percent: f64::NAN,
            maximum_percent: 10.0,
            manual_percent: 101.0,
            low_temperature: 120.0,
            high_temperature: f64::NAN,
            critical_temperature: 59.0,
            hysteresis: 16.0,
            step_up_per_second: 0.0,
            step_down_per_second: f64::INFINITY,
            down_delay_seconds: 100.0,
        });
        assert_eq!(
            normalized,
            FanProfileNumbers {
                minimum_percent: 30.0,
                maximum_percent: 30.0,
                manual_percent: 100.0,
                low_temperature: 95.0,
                high_temperature: 80.0,
                critical_temperature: 60.0,
                hysteresis: 15.0,
                step_up_per_second: 1.0,
                step_down_per_second: 8.0,
                down_delay_seconds: 60.0,
            }
        );
    }

    #[test]
    fn hysteresis_suppresses_only_small_temperature_falls() {
        assert_eq!(apply_hysteresis(59.0, Some(60.0), 2.0), Some(60.0));
        assert_eq!(apply_hysteresis(58.0, Some(60.0), 2.0), Some(58.0));
        assert_eq!(apply_hysteresis(61.0, Some(60.0), 2.0), Some(61.0));
        assert_eq!(apply_hysteresis(59.0, None, 2.0), Some(59.0));
    }

    #[test]
    fn output_rate_limit_honors_rise_rate_fall_rate_and_down_delay() {
        assert_eq!(
            limit_change(FanRateLimitInput {
                desired: 100.0,
                last_percent: 70.0,
                elapsed_seconds: 1.0,
                is_falling: false,
                falling_seconds: 0.0,
                down_delay_seconds: 3.0,
                step_up_per_second: 25.0,
                step_down_per_second: 8.0,
            }),
            Some(95.0)
        );
        assert_eq!(
            limit_change(FanRateLimitInput {
                desired: 20.0,
                last_percent: 70.0,
                elapsed_seconds: 1.0,
                is_falling: true,
                falling_seconds: 2.0,
                down_delay_seconds: 3.0,
                step_up_per_second: 25.0,
                step_down_per_second: 8.0,
            }),
            Some(70.0)
        );
        assert_eq!(
            limit_change(FanRateLimitInput {
                desired: 20.0,
                last_percent: 70.0,
                elapsed_seconds: 1.0,
                is_falling: true,
                falling_seconds: 3.0,
                down_delay_seconds: 3.0,
                step_up_per_second: 25.0,
                step_down_per_second: 8.0,
            }),
            Some(62.0)
        );
    }

    #[test]
    fn runtime_policy_rejects_non_finite_state_for_csharp_fallback() {
        assert_eq!(apply_hysteresis(f64::NAN, Some(60.0), 2.0), None);
        assert_eq!(
            limit_change(FanRateLimitInput {
                desired: f64::NAN,
                last_percent: 70.0,
                elapsed_seconds: 1.0,
                is_falling: false,
                falling_seconds: 0.0,
                down_delay_seconds: 3.0,
                step_up_per_second: 25.0,
                step_down_per_second: 8.0,
            }),
            None
        );
    }
}
