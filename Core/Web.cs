using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace PeripeteiaModManager
{
    /// <summary>Direct downloads: the mod list, the pictures and BepInEx. Mods come through the ModDB window instead.</summary>
    static class Web
    {
        /// <summary>The BepInEx build the mods are made for, from BepInEx's own server.</summary>
        public const string BepInEx = "https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip";
        public const string BepInExPage = "https://builds.bepinex.dev/projects/bepinex_be";

        public static string ManagerVersion => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        static HttpClient Client(int seconds)
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(seconds) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PeripeteiaModManager/" + ManagerVersion);
            return client;
        }

        public static async Task<string> GetText(string address)
        {
            using (var client = Client(10)) return await client.GetStringAsync(address).ConfigureAwait(false);
        }

        /// <param name="progress">Gets the bytes so far and the full size (0 when unknown).</param>
        /// <param name="since">Only download it if it has changed since then.</param>
        /// <returns>false when it hasn't changed.</returns>
        public static async Task<bool> Download(string address, string file, Action<long, long> progress, CancellationToken cancel, DateTime? since = null)
        {
            using (var client = Client(1800))
            using (var question = new HttpRequestMessage(HttpMethod.Get, address) { Headers = { IfModifiedSince = since } })
            using (var answer = await client.SendAsync(question, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
            {
                if (since != null && answer.StatusCode == HttpStatusCode.NotModified) return false;
                answer.EnsureSuccessStatusCode();
                long size = answer.Content.Headers.ContentLength ?? 0, done = 0;
                using (cancel.Register(answer.Dispose))     // a read that waits for the server only stops this way
                using (var from = await answer.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var to = File.Create(file))
                {
                    var buffer = new byte[81920];
                    int count;
                    while ((count = await from.ReadAsync(buffer, 0, buffer.Length, cancel).ConfigureAwait(false)) > 0)
                    {
                        to.Write(buffer, 0, count);
                        progress(done += count, size);
                    }
                }
                if (size > 0 && done != size) throw new IOException("The download stopped early.");
                return true;
            }
        }
    }
}
