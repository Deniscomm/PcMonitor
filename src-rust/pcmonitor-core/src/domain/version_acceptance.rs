use std::fmt;

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord)]
pub(crate) struct ReleaseVersion([u32; 3]);

impl ReleaseVersion {
    pub(crate) fn parse(value: &str) -> Option<Self> {
        let components = value.split('.').collect::<Vec<_>>();
        if !(3..=4).contains(&components.len()) {
            return None;
        }

        let major = components[0].parse().ok()?;
        let minor = components[1].parse().ok()?;
        let patch = components[2].parse().ok()?;
        if components.len() == 4 {
            components[3].parse::<u32>().ok()?;
        }

        Some(Self([major, minor, patch]))
    }
}

impl fmt::Display for ReleaseVersion {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(formatter, "{}.{}.{}", self.0[0], self.0[1], self.0[2])
    }
}

pub(crate) fn should_show_indicator(
    current_version: ReleaseVersion,
    accepted_versions: &[ReleaseVersion],
) -> bool {
    !accepted_versions
        .iter()
        .any(|accepted_version| *accepted_version >= current_version)
}

#[cfg(test)]
mod tests {
    use super::{should_show_indicator, ReleaseVersion};

    #[test]
    fn parses_three_part_versions_and_normalizes_four_part_versions() {
        let three_part = ReleaseVersion::parse("1.2.3").expect("valid version should parse");
        let four_part = ReleaseVersion::parse("1.2.3.9").expect("revision should parse");
        assert_eq!(three_part, four_part);
        assert_eq!(three_part.to_string(), "1.2.3");
    }

    #[test]
    fn rejects_incomplete_and_non_numeric_versions() {
        assert!(ReleaseVersion::parse("1.2").is_none());
        assert!(ReleaseVersion::parse("1.2.x").is_none());
        assert!(ReleaseVersion::parse("1.2.3-beta").is_none());
        assert!(ReleaseVersion::parse("1.2.3.4.5").is_none());
    }

    #[test]
    fn accepted_current_or_newer_version_hides_the_indicator() {
        let current = ReleaseVersion::parse("1.2.3").expect("valid version should parse");
        let newer = ReleaseVersion::parse("1.2.4").expect("valid version should parse");
        assert!(!should_show_indicator(current, &[current]));
        assert!(!should_show_indicator(current, &[newer]));
    }

    #[test]
    fn accepted_older_version_does_not_hide_a_newer_release() {
        let current = ReleaseVersion::parse("1.2.4").expect("valid version should parse");
        let older = ReleaseVersion::parse("1.2.3").expect("valid version should parse");
        assert!(should_show_indicator(current, &[older]));
    }
}
