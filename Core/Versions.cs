using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace PeripeteiaModManager
{
    /// <summary>Compares version texts such as "1.2", "1.2.0", "v1.2" and "0.3.0-test".</summary>
    static class Versions
    {
        /// <returns>Below 0 when a is older than b, 0 when they are the same, above 0 when a is newer.</returns>
        public static int Compare(string a, string b)
        {
            Split(a, out var numbersA, out var restA);
            Split(b, out var numbersB, out var restB);
            for (int i = 0; i < Math.Max(numbersA.Length, numbersB.Length); i++)
            {
                int c = At(numbersA, i).CompareTo(At(numbersB, i));
                if (c != 0) return c;
            }
            // "1.0.0-test" comes before "1.0.0"
            if (restA == "" || restB == "") return (restA == "" ? 1 : 0) - (restB == "" ? 1 : 0);
            return string.Compare(restA, restB, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The version in a name, like 1.2.0 in "Mod-v1.2.0-beta", or null. Three numbers are enough: ModDB puts ".1" behind a name that it has had before.
        /// </summary>
        public static string In(string name)
        {
            var found = Regex.Match(name ?? "", @"(?<![\d.])\d+(\.\d+){1,2}(?!\d)");
            return found.Success ? found.Value : null;
        }

        static long At(long[] numbers, int i) => i < numbers.Length ? numbers[i] : 0;

        static void Split(string version, out long[] numbers, out string rest)
        {
            version = (version ?? "").Trim();
            if (version.StartsWith("v", StringComparison.OrdinalIgnoreCase)) version = version.Substring(1);
            int plus = version.IndexOf('+');            // "+..." only says which build it is
            if (plus >= 0) version = version.Substring(0, plus);
            int end = 0;
            while (end < version.Length && (char.IsDigit(version[end]) || version[end] == '.')) end++;
            numbers = version.Substring(0, end).Split('.').Select(p => long.TryParse(p, out var n) ? n : 0).ToArray();
            rest = version.Substring(end).Trim('-', ' ');
        }
    }
}
