using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Brisa
{
    internal static class PreviewImages
    {
        private static readonly SemaphoreSlim Slots = new SemaphoreSlim(4);
        private const int Limit = 384 * 1024;
        private const long DiskBytes = 8 * 1024 * 1024;
        private const int DiskCount = 192;
        private static readonly object CacheGate = new object();
        private static readonly Regex ImagePath = new Regex(@"\A/vi/([A-Za-z0-9_-]{11})/mqdefault\.jpg\z");
        private static readonly Regex CacheName = new Regex(@"\A[0-9A-F]{22}\.jpg\z");
        private static string CacheFolder { get { return Path.Combine(Bootstrap.Data, "thumbs-v1"); } }

        internal static Uri Address(string source)
        {
            Uri uri;
            if (!Uri.TryCreate(source, UriKind.Absolute, out uri) || !String.IsNullOrEmpty(uri.UserInfo) ||
                !uri.IsDefaultPort || (uri.Scheme != "https" && uri.Scheme != "http")) return null;
            var video = Playlist.YoutubeVideoUrl(uri);
            return video == null ? null : new Uri("https://i.ytimg.com/vi/" + video.Query.Substring(3) + "/mqdefault.jpg");
        }

        internal static async Task<BitmapSource> Load(Uri address)
        {
            if (address == null || !address.IsAbsoluteUri || address.Scheme != "https" ||
                address.Host != "i.ytimg.com" || !address.IsDefaultPort || address.UserInfo.Length != 0 ||
                address.Query.Length != 0 || address.Fragment.Length != 0) return null;
            Match path = ImagePath.Match(address.AbsolutePath);
            if (!path.Success) return null;
            await Slots.WaitAsync().ConfigureAwait(false);
            try
            {
                string id = path.Groups[1].Value;
                return await Task.Run(() => LoadCached(address, id)).ConfigureAwait(false);
            }
            finally { Slots.Release(); }
        }

        private static BitmapSource LoadCached(Uri address, string id)
        {
            // Video IDs are case sensitive; ordinary Windows filenames are not.
            string key = BitConverter.ToString(System.Text.Encoding.ASCII.GetBytes(id)).Replace("-", "");
            string path = Path.Combine(CacheFolder, key + ".jpg");
            lock (CacheGate)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        BitmapSource cached;
                        using (var file = File.OpenRead(path)) cached = Decode(file);
                        if (cached != null) return cached;
                        File.Delete(path);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            byte[] bytes = Fetch(address);
            if (bytes == null) return null;
            BitmapSource image;
            using (var file = new MemoryStream(bytes, false)) image = Decode(file);
            if (image != null) SaveCached(path, bytes);
            return image;
        }

        private static void SaveCached(string path, byte[] bytes)
        {
            lock (CacheGate)
            {
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    Directory.CreateDirectory(CacheFolder);
                    if (File.Exists(path)) return;
                    File.WriteAllBytes(temporary, bytes);
                    File.Move(temporary, path);
                    var records = new DirectoryInfo(CacheFolder).EnumerateFiles("*.jpg")
                        .Where(file => CacheName.IsMatch(file.Name))
                        .OrderByDescending(file => String.Equals(file.FullName, path, StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(file => file.LastWriteTimeUtc).ToArray();
                    long total = 0;
                    for (int i = 0; i < records.Length; i++)
                    {
                        total += records[i].Length;
                        if (i >= DiskCount || total > DiskBytes) records[i].Delete();
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                finally
                {
                    try { if (File.Exists(temporary)) File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static byte[] Fetch(Uri address)
        {
            var request = (HttpWebRequest)WebRequest.Create(address);
            request.AllowAutoRedirect = false;
            request.Timeout = 3500;
            request.ReadWriteTimeout = 2500;
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var input = response.GetResponseStream())
                {
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > Limit ||
                        !response.ContentType.StartsWith("image/jpeg", StringComparison.OrdinalIgnoreCase)) return null;
                    return ReadLimited(input);
                }
            }
            catch (WebException) { return null; }
            catch (IOException) { return null; }
        }

        private static byte[] ReadLimited(Stream input)
        {
            using (var data = new MemoryStream())
            {
                var buffer = new byte[8192]; int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (data.Length + count > Limit) return null;
                    data.Write(buffer, 0, count);
                }
                return data.ToArray();
            }
        }

        internal static BitmapSource Decode(Stream input)
        {
            byte[] bytes = ReadLimited(input);
            if (bytes == null || bytes.Length < 3 || bytes[0] != 255 || bytes[1] != 216) return null;
            try
            {
                using (var data = new MemoryStream(bytes, false))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 320;
                    bmp.StreamSource = data;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch (FileFormatException) { return null; }
            catch (NotSupportedException) { return null; }
        }
    }
}