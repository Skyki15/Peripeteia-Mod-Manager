using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PeripeteiaModManager
{
    /// <summary>
    /// The mods' pictures, straight from ModDB's picture server. The manager keeps them as long as a browser would,
    /// then it asks ModDB whether they have changed.
    /// </summary>
    static class Pictures
    {
        /// <summary>Only the tests change this.</summary>
        public static string Server = "https://media.moddb.com/";

        public static bool IsAddress(string address) => address != null && address.StartsWith(Server, StringComparison.Ordinal);

        /// <returns>The picture's file on this computer.</returns>
        public static async Task<string> Get(string address)
        {
            string file = Path.Combine(Store.SubFolder("Pictures"), Name(address)), part = file + ".part";
            bool have = File.Exists(file);
            if (have && File.GetLastWriteTime(file) > DateTime.Now.AddDays(-7)) return file;     // ModDB tells browsers 7 days
            try
            {
                if (await Web.Download(address, part, (done, size) => { }, CancellationToken.None, have ? File.GetLastWriteTimeUtc(file) : (DateTime?)null).ConfigureAwait(false))
                {
                    File.Delete(file);
                    File.Move(part, file);
                }
                File.SetLastWriteTime(file, DateTime.Now);
            }
            catch (Exception e) when (have) { Store.Log($"Picture {address}: {e.Message}"); }     // the old one will do
            return file;
        }

        static string Name(string address)
        {
            using (var md5 = MD5.Create()) return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(address))).Replace("-", "");
        }
    }
}
