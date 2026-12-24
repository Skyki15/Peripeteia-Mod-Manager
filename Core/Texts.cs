using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace PeripeteiaModManager
{
    /// <summary>A language of the manager. Its texts are in Languages\(name).txt and its flag is Languages\(name).png.</summary>
    sealed class LanguageInfo
    {
        /// <summary>The name in English, for the files and the settings.</summary>
        public string Name { get; }
        /// <summary>What its speakers call it.</summary>
        public string OwnName { get; }
        /// <summary>How numbers are written.</summary>
        public CultureInfo Culture { get; }
        readonly string onWindows, onLinux;
        readonly Lazy<Dictionary<string, string>> texts;

        /// <param name="onWindows">Fonts for signs that the manager's normal font doesn't have, on Windows and on Linux.</param>
        public LanguageInfo(string name, string ownName, string culture, string onWindows = "", string onLinux = "")
        {
            Name = name;
            OwnName = ownName;
            Culture = CultureInfo.GetCultureInfo(culture);
            this.onWindows = onWindows;
            this.onLinux = onLinux;
            texts = new Lazy<Dictionary<string, string>>(() => Texts.Read(name));
        }

        /// <summary>English text, translation. Empty for English itself.</summary>
        public Dictionary<string, string> Translations => texts.Value;

        /// <summary>The manager's normal font, and after it the ones for this language.</summary>
        public string Fonts(string normal) => normal + (Linux.Here ? onLinux : onWindows);
    }

    /// <summary>Everything the manager says, in the player's language. The code has the English texts, and they are the keys for the others.</summary>
    static class Texts
    {
        /// <summary>The same languages as in the Peripeteia Localization Framework.</summary>
        public static readonly LanguageInfo[] Languages =
        {
            new LanguageInfo("English", "English", "en-US"),
            new LanguageInfo("German", "Deutsch", "de-DE"),
            new LanguageInfo("French", "Français", "fr-FR"),
            new LanguageInfo("Spanish", "Español", "es-ES"),
            new LanguageInfo("Italian", "Italiano", "it-IT"),
            new LanguageInfo("Brazilian Portuguese", "Português (Brasil)", "pt-BR"),
            new LanguageInfo("Polish", "Polski", "pl-PL"),
            new LanguageInfo("Russian", "Русский", "ru-RU"),
            new LanguageInfo("Ukrainian", "Українська", "uk-UA"),
            new LanguageInfo("Japanese", "日本語", "ja-JP", ", Yu Gothic UI, Meiryo UI", ", Noto Sans CJK JP, Noto Sans JP, IPAGothic, MS Gothic"),
            new LanguageInfo("Korean", "한국어", "ko-KR", ", Malgun Gothic", ", Noto Sans CJK KR, Noto Sans KR, NanumGothic, Malgun Gothic"),
            new LanguageInfo("Simplified Chinese", "简体中文", "zh-CN", ", Microsoft YaHei UI", ", Noto Sans CJK SC, Noto Sans SC, WenQuanYi Micro Hei, Microsoft YaHei")
        };

        public static LanguageInfo Now = Languages[0];

        /// <returns>English when there is no such language.</returns>
        public static LanguageInfo Find(string name) => Languages.FirstOrDefault(l => l.Name == name) ?? Languages[0];

        /// <summary>The text in the player's language. Without a translation it stays English.</summary>
        /// <param name="english">Has {0}, {1}... where the values go. Write it out in the call: a test looks for the translations of all of them.</param>
        public static string T(string english, params object[] values)
        {
            if (!Now.Translations.TryGetValue(english, out var text))
                text = Linux.Here ? english.Replace("Recycle Bin", "trash") : english;
            return values.Length == 0 ? text : string.Format(Now.Culture, text, values);
        }

        /// <summary>A day, the way the player's language writes it. In English 12/5 could be in May or in December.</summary>
        public static string Day(DateTime time) => time.ToString(Now == Languages[0] ? "MMM d, yyyy" : "d", Now.Culture);

        /// <summary>Lines like "English = translation". \n is a new line, and lines that start with # are remarks.</summary>
        public static Dictionary<string, string> Read(string language)
        {
            var texts = new Dictionary<string, string>();
            using (var file = Assembly.GetExecutingAssembly().GetManifestResourceStream(language + ".txt"))
            {
                if (file == null) return texts;
                using (var reader = new StreamReader(file, Encoding.UTF8))
                    while (reader.ReadLine() is string line)
                    {
                        int equals = line.IndexOf(" = ", StringComparison.Ordinal);
                        if (equals > 0 && !line.StartsWith("#")) texts[line.Substring(0, equals).Replace("\\n", "\n")] = line.Substring(equals + 3).Trim().Replace("\\n", "\n");
                    }
            }
            return texts;
        }
    }
}
