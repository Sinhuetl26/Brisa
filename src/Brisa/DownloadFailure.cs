using System;
using System.Text.RegularExpressions;

namespace Brisa
{
    internal enum FailureKind { None, Transient, Unavailable, Other, Forbidden, Local }

    internal sealed class DownloadFailure : Exception
    {
        private static readonly Regex Status = Pattern(@"\b(?:http(?:\s+error|\s+status(?:\s+code)?|/\d+(?:\.\d+)?)?\s*[:=]?\s+|response\s+status(?:\s+code)?\s*[:=]?\s+)(?<code>[45]\d{2})\b");
        private static readonly Regex Unavailable = Pattern(@"\b(?:copyright\s+(?:claim|report|infringement|grounds)|(?:private|deleted|removed|members-only)\s+(?:video|playlist)|(?:video|playlist)\s+(?:is\s+|has\s+been\s+|was\s+)?(?:private|deleted|removed|unavailable)|not\s+available\s+in\s+your\s+country|not\s+made\s+this\s+video\s+available\s+in\s+your\s+country|available\s+to\s+(?:this\s+channel.s\s+)?members\s+only|has\s+been\s+removed)\b");
        private static readonly Regex Transient = Pattern(@"\b(?:timed?\s*out|timeout(?:error)?|connection\s+(?:reset|aborted|refused)|temporary\s+failure\s+in\s+name\s+resolution|network\s+is\s+unreachable|remote\s+end\s+closed\s+connection|incompleteread|incomplete\s+read|winerror\s+100(?:53|54|60))\b");
        private static readonly Regex Manual = Pattern(@"\b(?:no\s+space\s+left|disk\s+full|permission\s+denied|access\s+is\s+denied|unsupported\s+url|invalid\s+url|(?:ffmpeg|ffprobe)\s+(?:not\s+found|is\s+not\s+installed)|sign\s+in\s+to\s+confirm)\b");

        public FailureKind Kind { get; private set; }
        public string Raw { get; private set; }

        public DownloadFailure(string message, string raw) : base(message)
        {
            Raw = raw;
            Kind = Classify(raw);
        }

        internal static FailureKind Classify(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return FailureKind.Other;

            // Keep the original detail untouched. Prefer actual error lines to
            // titles, progress, warnings and already-recovered retry messages.
            var errors = Regex.Matches(raw, @"(?im)^[^\S\r\n]*ERROR\s*:[^\r\n]*");
            string detail = raw;
            if (errors.Count > 0)
            {
                var lines = new string[errors.Count];
                for (int i = 0; i < lines.Length; i++) lines[i] = errors[i].Value;
                detail = String.Join("\n", lines);
            }

            if (Unavailable.IsMatch(detail) || Pattern(@"\b(?:drm|copyright (?:claim|strike|owner|holder|takedown)|blocked (?:in|by)|private content|subscription required|age.restricted|login required|sign in to|requires authentication|no longer available|geo.blocked|access restricted|premium.only|content removed)\b").IsMatch(detail))
                return FailureKind.Unavailable;

            bool transientStatus = false;
            bool manualStatus = false, forbidden = false;
            foreach (Match match in Status.Matches(detail))
            {
                switch (match.Groups["code"].Value)
                {
                    case "401": case "404": case "410": case "451": return FailureKind.Unavailable;
                    case "403": forbidden = true; break;
                    case "408": case "429":
                        transientStatus = true; break;
                    default:
                        if (match.Groups["code"].Value.StartsWith("5")) transientStatus = true;
                        else manualStatus = true;
                        break;
                }
            }
            if (forbidden) return FailureKind.Forbidden;
            if (Pattern(@"\b(?:disk full|no space left|not enough space|permission denied|access is denied|read.only file system|winerror (?:5|112)|errno (?:13|28))\b").IsMatch(detail))
                return FailureKind.Local;
            if (manualStatus || Manual.IsMatch(detail)) return FailureKind.Other;
            if (transientStatus || Transient.IsMatch(detail)) return FailureKind.Transient;
            return FailureKind.Other;
        }

        internal static string Reason(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            if (Pattern(@"\bdrm\b").IsMatch(raw)) return "Protegido por DRM";
            if (Pattern(@"\bcopyright (?:claim|strike|owner|holder|takedown|report|infringement|grounds)\b").IsMatch(raw)) return "Retirado por derechos de autor";
            if (Pattern(@"\b(?:private video|video is private)\b").IsMatch(raw)) return "El vídeo es privado.";
            if (Pattern(@"\b(?:members.only|members\s+only)\b").IsMatch(raw)) return "Solo para miembros";
            if (Pattern(@"\b(?:not available in your country|not made this video available in your country)\b").IsMatch(raw))
                return "No disponible en tu región";
            if (Pattern(@"\b(?:sign in|log in)\b").IsMatch(raw)) return "El sitio pide iniciar sesión para acceder a este contenido.";
            if (Pattern(@"\b(?:disk full|no space left|not enough space)\b").IsMatch(raw)) return "No hay espacio en el disco";
            if (Pattern(@"\b(?:access is denied|permission denied)\b").IsMatch(raw)) return "Permiso denegado";
            if (Pattern(@"\b(?:unsupported|invalid) url\b").IsMatch(raw)) return "Este enlace no es compatible con yt-dlp.";
            if (Pattern(@"requested format is not available").IsMatch(raw)) return "No hay un formato compatible con esa calidad. Prueba otra resolución.";
            return null;
        }

        private static Regex Pattern(string pattern)
        {
            return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }
}