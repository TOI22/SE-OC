using System;
using System.Text.RegularExpressions;
namespace SEOC.Shared.Common {
    public static class IdSanitizer {
        private static readonly Regex _invalid = new Regex(@"[^A-Za-z0-9_\-]", RegexOptions.Compiled);
        private const int MaxLength = 64;
        public static string Sanitize(string raw) {
            if (string.IsNullOrWhiteSpace(raw)) return "unnamed";
            var sanitized = _invalid.Replace(raw.Trim(), "_").Trim('_');
            if (sanitized.Length > MaxLength) sanitized = sanitized.Substring(0, MaxLength);
            return string.IsNullOrEmpty(sanitized) ? "unnamed" : sanitized;
        }
        public static bool IsValid(string id) => !string.IsNullOrWhiteSpace(id) && id.Length <= MaxLength && !_invalid.IsMatch(id);
    }
}
