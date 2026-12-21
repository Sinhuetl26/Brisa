using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace Brisa
{
    // The extractor supplies metadata; every queued item still uses the normal single-link downloader.
    internal sealed class Playlist
    {
        public string Title;
        public readonly List<string> Links = new List<string>();
        public readonly List<string> Titles = new List<string>();

        private static bool WebUri(string text, out Uri uri)
        {
            return Uri.TryCreate(text, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                String.IsNullOrEmpty(uri.UserInfo);
        }

        public static Uri InspectionUrl(Uri uri)
        {
            string host = uri.IdnHost.ToLowerInvariant();
            bool youtube = host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal) ||
                host == "youtu.be";
            bool list = false;
            foreach (string part in uri.Query.TrimStart('?').Split('&'))
                if (part.StartsWith("list=", StringComparison.Ordinal) && part.Length > 5) list = true;
            if (youtube && (list || uri.AbsolutePath.StartsWith("/playlist", StringComparison.OrdinalIgnoreCase))) return uri;
            if (!youtube && (uri.AbsolutePath.StartsWith("/playlist/", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath.EndsWith(".rss", StringComparison.OrdinalIgnoreCase))) return uri;
            return null;
        }

        private static string Value(IDictionary<string, object> data, string key)
        {
            object value;
            return data.TryGetValue(key, out value) ? value as string : null;
        }

        public static Playlist Parse(string json, CancellationToken token)
        {
            var parsed = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.DeserializeObject(json)
                as IDictionary<string, object>;
            object raw;
            if (parsed == null || !parsed.TryGetValue("entries", out raw) || !(raw is IEnumerable) || raw is string)
                throw new InvalidOperationException(L.T("No se encontraron pistas en el enlace de lista."));
            var list = new Playlist { Title = Value(parsed, "title") };
            foreach (object entry in (IEnumerable)raw)
            {
                token.ThrowIfCancellationRequested();
                var item = entry as IDictionary<string, object>;
                if (item == null) continue;
                Uri uri;
                string url = Value(item, "webpage_url"), fallback = Value(item, "url");
                if (WebUri(url, out uri) || WebUri(fallback, out uri))
                {
                    list.Links.Add(uri.AbsoluteUri);
                    list.Titles.Add(Value(item, "title"));
                }
                else
                {
                    string id = Value(item, "id"), key = Value(item, "ie_key") ?? "";
                    if (key.Equals("Youtube", StringComparison.OrdinalIgnoreCase) && id != null &&
                        System.Text.RegularExpressions.Regex.IsMatch(id, @"^[A-Za-z0-9_-]{11}$"))
                    {
                        list.Links.Add("https://www.youtube.com/watch?v=" + id);
                        list.Titles.Add(Value(item, "title"));
                    }
                }
            }
            if (list.Links.Count == 0)
                throw new InvalidOperationException(L.T("La lista no devolvió pistas accesibles."));
            return list;
        }

        public string CreateFolder(string parent)
        {
            string name = String.IsNullOrWhiteSpace(Title) ? "Playlist" : Title;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = "Lista - " + name.Trim();
            int available = Math.Min(56, 190 - Path.GetFullPath(parent).Length - 1 - 40 - 7);
            if (available < 5) throw new IOException(L.T("Elige una carpeta de destino con una ruta más corta."));
            if (name.Length > available) name = name.Substring(0, available);
            name = name.TrimEnd('.', ' ');
            string candidate = Path.Combine(parent, name);
            for (int n = 2; Directory.Exists(candidate) || File.Exists(candidate); n++)
                candidate = Path.Combine(parent, name + " (" + n.ToString(CultureInfo.InvariantCulture) + ")");
            Directory.CreateDirectory(candidate);
            return candidate;
        }
    }
}
