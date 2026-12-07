pub(crate) const RETENTION_MILLIS: i64 = 3 * 24 * 60 * 60 * 1_000;

pub(crate) fn is_expired(timestamp_millis: Option<i64>, cutoff_millis: i64) -> bool {
    timestamp_millis.is_some_and(|timestamp| timestamp < cutoff_millis)
}

pub(crate) fn parse_log_timestamp_millis(line: &str) -> Option<i64> {
    let bytes = line.as_bytes();
    if bytes.len() < 26
        || bytes[4] != b'-'
        || bytes[7] != b'-'
        || bytes[10] != b' '
        || bytes[13] != b':'
        || bytes[16] != b':'
        || bytes[19] != b' '
        || bytes[23] != b':'
    {
        return None;
    }

    let year = parse_digits(bytes, 0, 4)?;
    let month = parse_digits(bytes, 5, 7)?;
    let day = parse_digits(bytes, 8, 10)?;
    let hour = parse_digits(bytes, 11, 13)?;
    let minute = parse_digits(bytes, 14, 16)?;
    let second = parse_digits(bytes, 17, 19)?;
    let offset_hour = parse_digits(bytes, 21, 23)?;
    let offset_minute = parse_digits(bytes, 24, 26)?;

    if !(1..=12).contains(&month)
        || !(0..=23).contains(&hour)
        || !(0..=59).contains(&minute)
        || !(0..=59).contains(&second)
        || !(0..=23).contains(&offset_hour)
        || !(0..=59).contains(&offset_minute)
    {
        return None;
    }

    let max_day = days_in_month(year, month)?;
    if !(1..=max_day).contains(&day) {
        return None;
    }

    let offset_sign = match bytes[20] {
        b'+' => 1_i64,
        b'-' => -1_i64,
        _ => return None,
    };
    let local_seconds = days_from_civil(year, month, day)?
        .checked_mul(86_400)?
        .checked_add(hour.checked_mul(3_600)?)?
        .checked_add(minute.checked_mul(60)?)?
        .checked_add(second)?;
    let offset_seconds = offset_sign.checked_mul(
        offset_hour
            .checked_mul(3_600)?
            .checked_add(offset_minute.checked_mul(60)?)?,
    )?;

    local_seconds
        .checked_sub(offset_seconds)?
        .checked_mul(1_000)
}

fn parse_digits(bytes: &[u8], start: usize, end: usize) -> Option<i64> {
    let digits = bytes.get(start..end)?;
    if digits.iter().any(|byte| !byte.is_ascii_digit()) {
        return None;
    }
    digits.iter().try_fold(0_i64, |value, digit| {
        value.checked_mul(10)?.checked_add(i64::from(digit - b'0'))
    })
}

fn days_in_month(year: i64, month: i64) -> Option<i64> {
    let days = match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => 31,
        4 | 6 | 9 | 11 => 30,
        2 if is_leap_year(year) => 29,
        2 => 28,
        _ => return None,
    };
    Some(days)
}

fn is_leap_year(year: i64) -> bool {
    year % 4 == 0 && (year % 100 != 0 || year % 400 == 0)
}

fn days_from_civil(year: i64, month: i64, day: i64) -> Option<i64> {
    if !(1..=9_999).contains(&year) {
        return None;
    }

    let adjusted_year = year.checked_sub(i64::from(month <= 2))?;
    let era = adjusted_year.div_euclid(400);
    let year_of_era = adjusted_year - era * 400;
    let adjusted_month = month + if month > 2 { -3 } else { 9 };
    let day_of_year = (153 * adjusted_month + 2) / 5 + day - 1;
    let day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    era.checked_mul(146_097)?
        .checked_add(day_of_era)?
        .checked_sub(719_468)
}

#[cfg(test)]
mod tests {
    use super::{is_expired, parse_log_timestamp_millis, RETENTION_MILLIS};

    #[test]
    fn parses_timestamp_offsets_to_the_same_instant() {
        let east = parse_log_timestamp_millis("2026-12-03 15:00:00 +03:00 [INFO] x");
        let utc = parse_log_timestamp_millis("2026-12-03 12:00:00 +00:00 [INFO] x");
        assert_eq!(east, utc);
        assert!(east.is_some());
    }

    #[test]
    fn rejects_invalid_and_legacy_timestamps() {
        assert_eq!(parse_log_timestamp_millis("old line"), None);
        assert_eq!(
            parse_log_timestamp_millis("2026-02-30 12:00:00 +00:00 [INFO] x"),
            None
        );
        assert_eq!(
            parse_log_timestamp_millis("2026-12-03 12:00:00 ?00:00 [INFO] x"),
            None
        );
    }

    #[test]
    fn expiration_preserves_unparseable_lines_and_uses_three_days() {
        let cutoff = 2_000_000;
        assert!(is_expired(Some(cutoff - 1), cutoff));
        assert!(!is_expired(Some(cutoff), cutoff));
        assert!(!is_expired(None, cutoff));
        assert_eq!(RETENTION_MILLIS, 259_200_000);
    }
}
