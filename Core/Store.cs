using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace PeripeteiaModManager
{
    /// <summary>A problem the player can read and do something about. Its Message is English, for the log.</summary>
    class UserError : Exception
    {
        readonly string english;
        readonly object[] values;

        /// <summary>For the player, in their language.</summary>
        public string Shown => Texts.T(english, values);

        public UserError(string english, params object[] values) : this(null, english, values) { }

        public UserError(Exception cause, string english, params object[] values) : base(values.Length == 0 ? english : string.Format(english, values), cause)
        {
            this.english = english;
            this.values = values;
        }
    }

    [DataContract]
    sealed class Settings
    {
        [DataMember(Name = "gameFolder")] public string GameFolder { get; set; }
        /// <summary>The English name of the language. English until the player chooses one.</summary>
        [DataMember(Name = "language", EmitDefaultValue = false)] public string Language { get; set; }
    }

    /// <summary>The manager's own folder: settings, log, downloads and the browser's data.</summary>
    static class Store
    {
        public static string Folder { get; private set; }
        public static string LogFile => Path.Combine(Folder, "log.txt");
        static string SettingsFile => Path.Combine(Folder, "settings.json");

        public static void Open(string folder = null)
        {
            Folder = Path.GetFullPath(folder ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PeripeteiaModManager"));
            Directory.CreateDirectory(Folder);
            try
            {
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 500_000) File.Delete(LogFile);
                foreach (var old in new[] { "modlist.json", "addons.xml" }) File.Delete(Path.Combine(Folder, old));     // from version 1.0.0
                foreach (var leftover in new DirectoryInfo(SubFolder("Work")).GetDirectories())
                    if (leftover.CreationTime < DateTime.Now.AddDays(-1)) FileSwap.DeleteFolder(leftover.FullName);
                foreach (var file in new DirectoryInfo(SubFolder("Downloads")).GetFiles())
                    if (file.LastWriteTime < DateTime.Now.AddDays(-7)) file.Delete();
                foreach (var picture in new DirectoryInfo(SubFolder("Pictures")).GetFiles())
                    if (picture.LastWriteTime < DateTime.Now.AddDays(-30)) picture.Delete();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log("Tidying up: " + e.Message); }
        }

        public static string SubFolder(string name) => Directory.CreateDirectory(Path.Combine(Folder, name)).FullName;

        /// <summary>An empty folder to unpack into. The caller deletes it.</summary>
        public static string NewWorkFolder()
        {
            return Directory.CreateDirectory(Path.Combine(SubFolder("Work"), Path.GetRandomFileName())).FullName;
        }

        /// <summary>Makes a name that Windows takes for a file or folder.</summary>
        public static string FileName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

        /// <summary>A file name in the downloads folder that isn't taken yet.</summary>
        public static string NewDownload(string name)
        {
            name = FileName(name);
            for (int i = 1; ; i++)
            {
                var file = Path.Combine(SubFolder("Downloads"),
                    i == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
                if (!File.Exists(file)) return file;
            }
        }

        public static Settings LoadSettings()
        {
            try { if (File.Exists(SettingsFile)) return Json.Read<Settings>(File.ReadAllText(SettingsFile)); }
            catch (Exception e) { Log("Settings: " + e.Message); }
            return new Settings();
        }

        public static void Save(Settings settings) => File.WriteAllText(SettingsFile, Json.Write(settings));

        static readonly object logLock = new object();

        public static void Log(string text)
        {
            try { lock (logLock) File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}\r\n"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static class Json
    {
        public static T Read<T>(string text)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(text.TrimStart('\uFEFF'))))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }

        public static string Write<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true, "  "))
                    new DataContractJsonSerializer(typeof(T)).WriteObject(writer, value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }
}
