using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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

        public readonly List<int> Positions = new List<int>();
        public int TrackTotal { get; private set; }
        public int PositionWidth { get; private set; }

        public string FilePrefix(int index)
        {
            return Positions[index].ToString("D" + PositionWidth.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture) + " - ";
        }

        private static bool WebUri(string text, out Uri uri)
        {
            return Uri.TryCreate(text, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                String.IsNullOrEmpty(uri.UserInfo);
        }

        private static bool IsYoutube(string host)
        {
            return host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal) ||
                host == "youtu.be" || host == "www.youtu.be" ||
                host == "youtube-nocookie.com" || host == "www.youtube-nocookie.com";
        }

        private static string QueryParameter(Uri uri, string key)
        {
            foreach (string part in uri.Query.TrimStart('?').Split('&'))
            {
                int equals = part.IndexOf('=');
                if (equals > 0 && String.Equals(Uri.UnescapeDataString(part.Substring(0, equals)),
                    key, StringComparison.OrdinalIgnoreCase))
                {
                    string value = Uri.UnescapeDataString(part.Substring(equals + 1));
                    if (!String.IsNullOrEmpty(value)) return value;
                }
            }
            return null;
        }

        private static bool ValidId(string id, string pattern)
        {
            return id != null && System.Text.RegularExpressions.Regex.IsMatch(id, pattern);
        }

        public static Uri InspectionUrl(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri || !WebUri(uri.AbsoluteUri, out uri)) return null;
            if (IsYoutube(uri.IdnHost))
            {
                string id = QueryParameter(uri, "list");
                if (ValidId(id, @"\A[A-Za-z0-9_-]+\z"))
                    return new Uri("https://www.youtube.com/playlist?list=" + id);
                string path = uri.AbsolutePath.TrimEnd('/');
                if (path.Equals("/playlist", StringComparison.OrdinalIgnoreCase) ||
                    path.Equals("/embed/videoseries", StringComparison.OrdinalIgnoreCase))
                    return uri;
                return null;
            }
            if (uri.AbsolutePath.StartsWith("/playlist/", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath.EndsWith(".rss", StringComparison.OrdinalIgnoreCase)) return uri;
            return null;
        }

        internal static Uri YoutubeVideoUrl(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri || !WebUri(uri.AbsoluteUri, out uri) ||
                !IsYoutube(uri.IdnHost)) return null;
            string[] path = uri.AbsolutePath.Trim('/').Split('/');
            string id = null;
            if (uri.IdnHost == "youtu.be" || uri.IdnHost == "www.youtu.be")
                id = path.Length == 1 ? path[0] : null;
            else if (path.Length == 1 && path[0].Equals("watch", StringComparison.OrdinalIgnoreCase))
                id = QueryParameter(uri, "v");
            else if (path.Length == 2 && (path[0] == "embed" || path[0] == "shorts" ||
                path[0] == "live" || path[0] == "v"))
                id = path[1];
            return ValidId(id, @"\A[A-Za-z0-9_-]{11}\z")
                ? new Uri("https://www.youtube.com/watch?v=" + id) : null;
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
            int ordinal = 0;
            int declared = ReadPosition(parsed, "playlist_count", 0);
            int lastPosition = declared;
            foreach (object entry in (IEnumerable)raw)
            {
                token.ThrowIfCancellationRequested();
                ordinal++;
                var item = entry as IDictionary<string, object>;
                if (item == null) continue;
                int position = ReadPosition(item, "playlist_index", ordinal);
                lastPosition = Math.Max(lastPosition, position);
                Uri uri;
                string url = Value(item, "webpage_url"), fallback = Value(item, "url");
                if (!WebUri(url, out uri) && !WebUri(fallback, out uri))
                {
                    string id = Value(item, "id") ?? fallback;
                    string key = Value(item, "ie_key") ?? "";
                    if (!key.Equals("Youtube", StringComparison.OrdinalIgnoreCase) ||
                        !ValidId(id, @"\A[A-Za-z0-9_-]{11}\z")) continue;
                    uri = new Uri("https://www.youtube.com/watch?v=" + id);
                }
                list.Links.Add((YoutubeVideoUrl(uri) ?? uri).AbsoluteUri);
                list.Titles.Add(Value(item, "title"));
                list.Positions.Add(position);
            }
            if (declared >= Math.Max(lastPosition, ordinal)) list.TrackTotal = declared;
            list.PositionWidth = Math.Max(2, Math.Max(lastPosition, ordinal).ToString(CultureInfo.InvariantCulture).Length);
            if (list.Links.Count == 0)
                throw new InvalidOperationException(L.T("La lista no devolvió pistas accesibles."));
            if (!list.Positions.SequenceEqual(list.Positions.OrderBy(position => position)))
            {
                // OrderBy is stable: preserve extraction order for equal indices.
                var ordered = new Playlist { Title = list.Title, PositionWidth = list.PositionWidth, TrackTotal = list.TrackTotal };
                foreach (int i in Enumerable.Range(0, list.Positions.Count).OrderBy(i => list.Positions[i]))
                {
                    ordered.Links.Add(list.Links[i]);
                    ordered.Titles.Add(list.Titles[i]);
                    ordered.Positions.Add(list.Positions[i]);
                }
                return ordered;
            }
            return list;
        }

        private static int ReadPosition(IDictionary<string, object> data, string key, int fallback)
        {
            object raw;
            int value;
            return data.TryGetValue(key, out raw) && Int32.TryParse(Convert.ToString(raw,
                CultureInfo.InvariantCulture), NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
                value > 0 ? value : fallback;
        }
        public string CreateFolder(string parent, IEnumerable<string> occupiedDirectories = null)
        {
            string name = String.IsNullOrWhiteSpace(Title) ? "Playlist" : Title;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = "Lista - " + name.Trim();
            int available = Math.Min(56, 190 - Path.GetFullPath(parent).Length - 1 - 40 - 7);
            if (available < 5) throw new IOException(L.T("Elige una carpeta de destino con una ruta más corta."));
            if (name.Length > available) name = name.Substring(0, available);
            name = name.TrimEnd('.', ' ');
            var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (occupiedDirectories != null)
                foreach (string path in occupiedDirectories)
                    if (!String.IsNullOrWhiteSpace(path))
                        occupied.Add(Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string candidate = Path.Combine(parent, name);
            for (int n = 2; Directory.Exists(candidate) || File.Exists(candidate) || occupied.Contains(Path.GetFullPath(candidate)); n++)
                candidate = Path.Combine(parent, name + " (" + n.ToString(CultureInfo.InvariantCulture) + ")");
            // The directory is created only when a selected track starts.
            return candidate;
        }
    }
}
