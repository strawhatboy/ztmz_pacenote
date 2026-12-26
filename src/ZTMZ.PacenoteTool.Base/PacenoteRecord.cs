using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace ZTMZ.PacenoteTool.Base
{
    public class Pacenote
    {
        public string Note { set; get; }
        public IList<string> Modifiers { set; get; } = new List<string>();
        // Prefixes are ordinary playback calls in spoken order. Remember their
        // separator when a script is written back without changing audio consumers.
        internal bool IsPrefix { get; set; }

        public static Pacenote LoadFromString(string str)
        {
            if (string.IsNullOrWhiteSpace(str))
            {
                return null;
            }

            var parts = str.Split('/');
            // A voice pack can provide names absent from the catalog. Parsing
            // only needs the spelling and order, never a database connection.
            var result = new Pacenote { Note = parts[0].Trim() };
            for (int i = 1; i < parts.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(parts[i]))
                {
                    result.Modifiers.Add(parts[i].Trim());
                }
            }

            return result;
        }

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder(string.Empty);
            sb.Append(this.Note);
            foreach (var mod in this.Modifiers)
            {
                if (!string.IsNullOrEmpty(mod))
                {
                    sb.AppendFormat("/{0}", mod);
                }
            }

            return sb.ToString();
        }
    }

    public class PacenoteRecord
    {
        // The script directive also applies to calls with only /suffixes.
        // Their spelling alone cannot distinguish them from legacy calls.
        internal bool GroupedModifiers { get; init; }
        public float? Distance { set; get; }
        public List<Pacenote> Pacenotes { set; get; } = new List<Pacenote>();
        public List<Game.GamePacenoteAudioCueSpan> SourceAudioCueSpans { set; get; } = new();

        public string RawText { set; get; }

        public string Comment { set; get; }

        public static PacenoteRecord GetFromLine(string line)
            => GetFromLine(line, false);

        internal static PacenoteRecord GetFromLine(string line, bool grouped)
        {
            line = line.Trim();
            var commentParseResult = PacenoteRecord.ParseComment(line);
            var realContent = commentParseResult[0];
            var comment = commentParseResult[1];
            var rawTextParseResult = PacenoteRecord.ParseRawText(realContent);
            realContent = rawTextParseResult[0];
            var rawText = rawTextParseResult[1];
            // should also allow pacenote line like
            // 20:1_left,3_right,2_left/dont_cut
            // which has : between distance and pacenotes
            if (realContent.IndexOf(':') != -1) {
                realContent = realContent.Replace(':', ',');    // 简单粗暴
            }
            var parts = realContent.Split(',');
            if (parts.Length == 0)
            {
                return null;
            }

            var result = new PacenoteRecord { GroupedModifiers = grouped };
            // Commas separate tokens in a script. The decimal point is always a dot.
            if (float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var dis) && float.IsFinite(dis))
            {
                result.Distance = dis;
            }

            for (int i = 1; i < parts.Length; i++)
            {
                var call = parts[i].Trim();
                if (grouped && call.Contains('\\'))
                {
                    var fields = call.Split('\\', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length == 0) continue;
                    for (int j = 0; j < fields.Length - 1; j++)
                    {
                        var prefix = Pacenote.LoadFromString(fields[j]);
                        prefix.IsPrefix = true;
                        result.Pacenotes.Add(prefix);
                    }
                    call = fields[^1];
                }
                var note = Pacenote.LoadFromString(call);
                if (note != null)
                {
                    result.Pacenotes.Add(note);
                }
            }

            result.Comment = comment;
            result.RawText = rawText;

            return result;
        }

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            if (this.Distance.HasValue)
            {
                sb.Append(this.Distance.Value.ToString("R", CultureInfo.InvariantCulture));
            }

            var followsPrefix = false;
            foreach (var pacenote in Pacenotes)
            {
                sb.Append(followsPrefix ? '\\' : ',');
                sb.Append(pacenote.ToString());
                followsPrefix = pacenote.IsPrefix;
            }

            if (!string.IsNullOrEmpty(RawText))
            {
                sb.Append(" >").Append(RawText);
            }

            if (!string.IsNullOrEmpty(this.Comment))
            {
                if (this.Distance.HasValue)
                {
                    sb.Append("\t");
                }

                sb.Append(this.Comment);
            }

            return sb.ToString();
        }

        public static PacenoteRecord FromCrewChiefPacenoteRecord(DynamicPacenoteRecord record)
        {
            PacenoteRecord ret = new PacenoteRecord();
            ret.Distance = record.Distance;
            var pn = new Pacenote();
            var parts = record.Pacenote.Split(','); // for jannemod, one token fallback to several ztmz tokens, ugly but hope works well
            if (parts.Length <= 1) {
                pn.Note = record.Pacenote;
                ret.Pacenotes.Add(pn);
            }
            else {
                for (int i = 0; i < parts.Length; i++)
                {
                    ret.Pacenotes.Add(new Pacenote{ Note = parts[i].Trim() });
                }
                pn = ret.Pacenotes.Last();  // append modifier to the last one
            }
            if (!string.IsNullOrWhiteSpace(record.Modifier) && record.Modifier != "none")
            {
                pn.Modifiers = pn.Modifiers.Concat(record.Modifier.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
            }
            if (record.SourceAudioCue != null && ret.Pacenotes.Count > 0)
            {
                ret.SourceAudioCueSpans.Add(new Game.GamePacenoteAudioCueSpan
                {
                    PacenoteStartIndex = 0,
                    PacenoteCount = ret.Pacenotes.Count,
                    Cue = record.SourceAudioCue
                });
            }

            return ret;
        }

        public static string[] ParseComment(string line)
        {
            var commentIndex = line.IndexOf('#');
            string realContent;
            string comment;
            if (commentIndex != -1)
            {
                realContent = line.Substring(0, commentIndex);
                comment = line.Substring(commentIndex);
            }
            else
            {
                realContent = line;
                comment = string.Empty;
            }

            return new string[]
            {
                realContent, comment
            };
        }

        public static string[] ParseRawText(string line)
        {
            var commentIndex = line.IndexOf('>');
            string realContent;
            string rawText;
            if (commentIndex != -1)
            {
                realContent = line.Substring(0, commentIndex);
                rawText = line.Substring(commentIndex+1);
            }
            else
            {
                realContent = line;
                rawText = string.Empty;
            }

            return new string[]
            {
                realContent, rawText
            };
        }

        [Obsolete("This method is used for speech recognition to write script automatically which is not campatible now.")]
        public static string[] RawTextToAliases(string rawText)
        {
            var parts = rawText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            rawText = string.Join(' ', parts);
            var len = parts.Length;
            var cur = 0;
            List<string> result = new();
            while (cur < len)
            {
                int wordLen = Math.Min(len - cur, 4);
                while (wordLen > 0)
                {
                    var key = string.Join(' ', parts.Skip(cur).SkipLast(len - cur - wordLen));
                    if (ScriptResource.ALIAS_SPEECH_DICT[wordLen - 1].ContainsKey(key))
                    {
                        // jackpot
                        result.Add(ScriptResource.ALIAS_SPEECH_DICT[wordLen - 1][key]);
                        break;
                    }
                    wordLen--;
                }
                if (wordLen == 0)
                {
                    result.Add(parts[cur]); // not recognized.
                    cur += 1;
                } else
                {
                    cur += wordLen;
                }
            }
            return result.ToArray();
        }

        [Obsolete("This method is used for speech recognition to write script automatically which is not campatible now.")]
        public static string AliasesToPacenotes(string[] aliaes)
        {
            StringBuilder sb = new();
            for (var i = 0; i < aliaes.Length; i++)
            {
                var a = aliaes[i];
                if (ScriptResource.ALIAS_CONSTRUCTED.ContainsKey(a))
                {
                    var alias = ScriptResource.ALIAS_CONSTRUCTED[a];
                    if (alias.Item1 == ScriptResource.TYPE_PACENOTE && !ScriptResource.MODIFIERS.ContainsKey(alias.Item2) || i == 0)
                    {
                        sb.Append(",");
                        sb.Append(a);
                    }
                    else
                    {
                        sb.Append("/");
                        sb.Append(a);
                    }
                } else
                {
                    // not recognized
                    sb.Append("!");
                    sb.Append(a);
                }
            }
            return sb.ToString();
        }
    }
}
