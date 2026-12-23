using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using VailITVoice.Models;

namespace VailITVoice.Storage
{
    /// <summary>
    /// Everything VailITVoice stores lives in ONE SQLCipher-encrypted SQLite file:
    /// transcripts, speakers, screen captures (PNG blobs), audio (PCM blobs), summaries and secrets.
    /// Without the password the file is unreadable random bytes (AES-256).
    /// Full-text search uses SQLite FTS5.
    /// </summary>
    public sealed class Database : IDisposable
    {
        readonly SqliteConnection _cn;
        readonly object _lock = new object();
        SqliteTransaction? _tx;   // Microsoft.Data.Sqlite requires every command to join the open transaction
        public bool HasFts { get; private set; }
        public string Path { get; }

        static Database() { SQLitePCL.Batteries_V2.Init(); }

        Database(string path, SqliteConnection cn) { Path = path; _cn = cn; }

        public static bool Exists(string path) => File.Exists(path);

        /// <summary>Opens (or creates) the encrypted database. Throws <see cref="WrongPasswordException"/> on a bad password.</summary>
        public static Database Open(string path, string password)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var csb = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Password = password,          // Microsoft.Data.Sqlite issues PRAGMA key = '...'
                Pooling = false
            };
            var cn = new SqliteConnection(csb.ToString());
            try
            {
                cn.Open();     // Microsoft.Data.Sqlite applies the key here; a wrong key fails with error 26
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandText = "SELECT count(*) FROM sqlite_master;";
                    cmd.ExecuteScalar();
                }
            }
            catch (SqliteException)
            {
                cn.Dispose();
                throw new WrongPasswordException();
            }
            var db = new Database(path, cn);
            db.Migrate();
            return db;
        }

        public void ChangePassword(string newPassword)
        {
            lock (_lock)
            {
                using var cmd = _cn.CreateCommand();
                cmd.CommandText = "SELECT quote($p);";
                cmd.Parameters.AddWithValue("$p", newPassword);
                var quoted = (string)cmd.ExecuteScalar()!;
                cmd.Parameters.Clear();
                cmd.CommandText = "PRAGMA rekey = " + quoted + ";";
                cmd.ExecuteNonQuery();
            }
        }

        // ------------------------------------------------------------------ schema
        void Migrate()
        {
            Exec(@"
PRAGMA journal_mode = WAL;
PRAGMA foreign_keys = ON;
CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT);
CREATE TABLE IF NOT EXISTS conversations (
  id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, color TEXT NOT NULL,
  started_ms INTEGER NOT NULL, ended_ms INTEGER, consent_ms INTEGER,
  tags TEXT NOT NULL DEFAULT '', notes TEXT NOT NULL DEFAULT '',
  allow_cloud INTEGER NOT NULL DEFAULT 0, keep_audio INTEGER NOT NULL DEFAULT 1, language TEXT NOT NULL DEFAULT 'en');
CREATE TABLE IF NOT EXISTS speakers (
  id INTEGER PRIMARY KEY AUTOINCREMENT, conversation_id INTEGER NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
  source INTEGER NOT NULL, cluster_index INTEGER NOT NULL, label TEXT NOT NULL, color TEXT NOT NULL,
  centroid BLOB, sample_count INTEGER NOT NULL DEFAULT 0);
CREATE TABLE IF NOT EXISTS segments (
  id INTEGER PRIMARY KEY AUTOINCREMENT, conversation_id INTEGER NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
  speaker_id INTEGER REFERENCES speakers(id) ON DELETE SET NULL, source INTEGER NOT NULL,
  start_ms INTEGER NOT NULL, end_ms INTEGER NOT NULL, text TEXT NOT NULL, language TEXT NOT NULL DEFAULT 'en');
CREATE INDEX IF NOT EXISTS ix_segments_conv ON segments(conversation_id, start_ms);
CREATE TABLE IF NOT EXISTS audio (
  segment_id INTEGER PRIMARY KEY REFERENCES segments(id) ON DELETE CASCADE,
  sample_rate INTEGER NOT NULL, pcm BLOB NOT NULL, created_ms INTEGER NOT NULL);
CREATE TABLE IF NOT EXISTS captures (
  id INTEGER PRIMARY KEY AUTOINCREMENT, conversation_id INTEGER NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
  taken_ms INTEGER NOT NULL, kind TEXT NOT NULL, caption TEXT NOT NULL DEFAULT '',
  width INTEGER NOT NULL, height INTEGER NOT NULL, png BLOB NOT NULL);
CREATE INDEX IF NOT EXISTS ix_captures_conv ON captures(conversation_id, taken_ms);
CREATE TABLE IF NOT EXISTS summaries (
  id INTEGER PRIMARY KEY AUTOINCREMENT, conversation_id INTEGER NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
  kind INTEGER NOT NULL, interval_start_ms INTEGER, interval_end_ms INTEGER,
  text TEXT NOT NULL, model TEXT NOT NULL DEFAULT '', created_ms INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS ix_summaries_conv ON summaries(conversation_id, kind);
");
            try
            {
                Exec(@"
CREATE VIRTUAL TABLE IF NOT EXISTS segments_fts USING fts5(text, content='segments', content_rowid='id', tokenize='unicode61');
CREATE VIRTUAL TABLE IF NOT EXISTS summaries_fts USING fts5(text, content='summaries', content_rowid='id', tokenize='unicode61');
CREATE TRIGGER IF NOT EXISTS segments_ai AFTER INSERT ON segments BEGIN INSERT INTO segments_fts(rowid, text) VALUES (new.id, new.text); END;
CREATE TRIGGER IF NOT EXISTS segments_ad AFTER DELETE ON segments BEGIN INSERT INTO segments_fts(segments_fts, rowid, text) VALUES ('delete', old.id, old.text); END;
CREATE TRIGGER IF NOT EXISTS segments_au AFTER UPDATE OF text ON segments BEGIN
  INSERT INTO segments_fts(segments_fts, rowid, text) VALUES ('delete', old.id, old.text);
  INSERT INTO segments_fts(rowid, text) VALUES (new.id, new.text); END;
CREATE TRIGGER IF NOT EXISTS summaries_ai AFTER INSERT ON summaries BEGIN INSERT INTO summaries_fts(rowid, text) VALUES (new.id, new.text); END;
CREATE TRIGGER IF NOT EXISTS summaries_ad AFTER DELETE ON summaries BEGIN INSERT INTO summaries_fts(summaries_fts, rowid, text) VALUES ('delete', old.id, old.text); END;
");
                HasFts = true;
            }
            catch (SqliteException) { HasFts = false; }   // falls back to LIKE search
        }

        // ------------------------------------------------------------------ helpers
        // DateTime.UnixEpoch is missing in .NET Framework 4.8, so we define it ourselves.
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static long Ms(DateTime utc) => (long)(utc.ToUniversalTime() - Epoch).TotalMilliseconds;
        static DateTime FromMs(long ms) => Epoch.AddMilliseconds(ms);
        static DateTime? FromMs(object o) => o is DBNull || o == null ? (DateTime?)null : FromMs(Convert.ToInt64(o));
        static object Db(DateTime? d) => d.HasValue ? (object)Ms(d.Value) : DBNull.Value;

        void Exec(string sql, params (string, object?)[] p)
        {
            lock (_lock)
            {
                using var cmd = Cmd(sql, p);
                cmd.ExecuteNonQuery();
            }
        }

        SqliteCommand Cmd(string sql, (string, object?)[] p)
        {
            var cmd = _cn.CreateCommand();
            cmd.CommandText = sql;
            cmd.Transaction = _tx;
            foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            return cmd;
        }

        long Insert(string sql, params (string, object?)[] p)
        {
            lock (_lock)
            {
                using var cmd = Cmd(sql + "; SELECT last_insert_rowid();", p);
                return Convert.ToInt64(cmd.ExecuteScalar());
            }
        }

        List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object?)[] p)
        {
            lock (_lock)
            {
                var list = new List<T>();
                using var cmd = Cmd(sql, p);
                using var r = cmd.ExecuteReader();
                while (r.Read()) list.Add(map(r));
                return list;
            }
        }

        // ------------------------------------------------------------------ secrets / settings
        public string? GetSecret(string key) =>
            Query("SELECT value FROM settings WHERE key=$k", r => r.IsDBNull(0) ? null : r.GetString(0), ("$k", key)).FirstOrDefault();

        public void SetSecret(string key, string? value) =>
            Exec("INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));

        // ------------------------------------------------------------------ conversations
        public Conversation CreateConversation(string title, string color, string language, bool keepAudio)
        {
            var c = new Conversation { Title = title, Color = color, StartedUtc = DateTime.UtcNow, Language = language, KeepAudio = keepAudio };
            c.Id = Insert("INSERT INTO conversations(title,color,started_ms,language,keep_audio) VALUES($t,$c,$s,$l,$k)",
                ("$t", title), ("$c", color), ("$s", Ms(c.StartedUtc)), ("$l", language), ("$k", keepAudio ? 1 : 0));
            return c;
        }

        public void UpdateConversation(Conversation c) =>
            Exec(@"UPDATE conversations SET title=$t,color=$c,ended_ms=$e,consent_ms=$cs,tags=$tg,notes=$n,allow_cloud=$a,keep_audio=$k,language=$l WHERE id=$id",
                ("$t", c.Title), ("$c", c.Color), ("$e", Db(c.EndedUtc)), ("$cs", Db(c.ConsentUtc)), ("$tg", c.Tags),
                ("$n", c.Notes), ("$a", c.AllowCloud ? 1 : 0), ("$k", c.KeepAudio ? 1 : 0), ("$l", c.Language), ("$id", c.Id));

        public void DeleteConversation(long id) => Exec("DELETE FROM conversations WHERE id=$id", ("$id", id));

        static Conversation MapConversation(SqliteDataReader r) => new Conversation
        {
            Id = r.GetInt64(0), Title = r.GetString(1), Color = r.GetString(2), StartedUtc = FromMs(r.GetInt64(3)),
            EndedUtc = FromMs(r.GetValue(4)), ConsentUtc = FromMs(r.GetValue(5)), Tags = r.GetString(6), Notes = r.GetString(7),
            AllowCloud = r.GetInt64(8) != 0, KeepAudio = r.GetInt64(9) != 0, Language = r.GetString(10)
        };
        const string ConvCols = "id,title,color,started_ms,ended_ms,consent_ms,tags,notes,allow_cloud,keep_audio,language";

        public List<Conversation> ListConversations() =>
            Query($"SELECT {ConvCols} FROM conversations ORDER BY started_ms DESC", MapConversation);

        public Conversation? GetConversation(long id) =>
            Query($"SELECT {ConvCols} FROM conversations WHERE id=$id", MapConversation, ("$id", id)).FirstOrDefault();

        public ConversationData Load(long conversationId)
        {
            var d = new ConversationData { Conversation = GetConversation(conversationId) ?? new Conversation() };
            d.Speakers = ListSpeakers(conversationId);
            d.Segments = Query(@"SELECT s.id,s.conversation_id,s.speaker_id,s.source,s.start_ms,s.end_ms,s.text,s.language,
                                 (SELECT count(*) FROM audio a WHERE a.segment_id=s.id)
                                 FROM segments s WHERE s.conversation_id=$c ORDER BY s.start_ms", MapSegment, ("$c", conversationId));
            d.Captures = ListCaptures(conversationId, true);
            d.Summaries = ListSummaries(conversationId);
            return d;
        }

        // ------------------------------------------------------------------ speakers
        public List<Speaker> ListSpeakers(long conversationId) =>
            Query("SELECT id,conversation_id,source,cluster_index,label,color,centroid,sample_count FROM speakers WHERE conversation_id=$c ORDER BY source,cluster_index",
                r => new Speaker
                {
                    Id = r.GetInt64(0), ConversationId = r.GetInt64(1), Source = (AudioSource)r.GetInt32(2), ClusterIndex = r.GetInt32(3),
                    Label = r.GetString(4), Color = r.GetString(5), Centroid = r.IsDBNull(6) ? null : BytesToFloats((byte[])r.GetValue(6)),
                    SampleCount = r.GetInt32(7)
                }, ("$c", conversationId));

        public void SaveSpeaker(Speaker s)
        {
            var blob = s.Centroid == null ? null : FloatsToBytes(s.Centroid);
            if (s.Id == 0)
                s.Id = Insert("INSERT INTO speakers(conversation_id,source,cluster_index,label,color,centroid,sample_count) VALUES($c,$s,$i,$l,$col,$cent,$n)",
                    ("$c", s.ConversationId), ("$s", (int)s.Source), ("$i", s.ClusterIndex), ("$l", s.Label), ("$col", s.Color), ("$cent", blob), ("$n", s.SampleCount));
            else
                Exec("UPDATE speakers SET label=$l,color=$col,centroid=$cent,sample_count=$n WHERE id=$id",
                    ("$l", s.Label), ("$col", s.Color), ("$cent", blob), ("$n", s.SampleCount), ("$id", s.Id));
        }

        // ------------------------------------------------------------------ segments + audio
        static Segment MapSegment(SqliteDataReader r) => new Segment
        {
            Id = r.GetInt64(0), ConversationId = r.GetInt64(1), SpeakerId = r.IsDBNull(2) ? (long?)null : r.GetInt64(2),
            Source = (AudioSource)r.GetInt32(3), StartUtc = FromMs(r.GetInt64(4)), EndUtc = FromMs(r.GetInt64(5)),
            Text = r.GetString(6), Language = r.GetString(7), HasAudio = r.FieldCount > 8 && r.GetInt64(8) > 0
        };

        public void AddSegment(Segment s, float[]? audio16k)
        {
            s.Id = Insert("INSERT INTO segments(conversation_id,speaker_id,source,start_ms,end_ms,text,language) VALUES($c,$sp,$src,$s,$e,$t,$l)",
                ("$c", s.ConversationId), ("$sp", s.SpeakerId), ("$src", (int)s.Source), ("$s", Ms(s.StartUtc)), ("$e", Ms(s.EndUtc)), ("$t", s.Text), ("$l", s.Language));
            if (audio16k != null && audio16k.Length > 0)
            {
                Exec("INSERT INTO audio(segment_id,sample_rate,pcm,created_ms) VALUES($id,16000,$pcm,$now)",
                    ("$id", s.Id), ("$pcm", FloatToPcm16(audio16k)), ("$now", Ms(DateTime.UtcNow)));
                s.HasAudio = true;
            }
        }

        public void UpdateSegmentText(long segmentId, string text, string language) =>
            Exec("UPDATE segments SET text=$t, language=$l WHERE id=$id", ("$t", text), ("$l", language), ("$id", segmentId));

        public void UpdateSegmentSpeaker(long segmentId, long? speakerId) =>
            Exec("UPDATE segments SET speaker_id=$s WHERE id=$id", ("$s", speakerId), ("$id", segmentId));

        public void DeleteSegment(long segmentId) => Exec("DELETE FROM segments WHERE id=$id", ("$id", segmentId));

        public float[]? GetAudio(long segmentId)
        {
            var b = Query("SELECT pcm FROM audio WHERE segment_id=$id", r => (byte[])r.GetValue(0), ("$id", segmentId)).FirstOrDefault();
            return b == null ? null : Pcm16ToFloat(b);
        }

        public void DeleteAudioForConversation(long conversationId) =>
            Exec("DELETE FROM audio WHERE segment_id IN (SELECT id FROM segments WHERE conversation_id=$c)", ("$c", conversationId));

        // ------------------------------------------------------------------ captures
        public void AddCapture(CaptureImage c) =>
            c.Id = Insert("INSERT INTO captures(conversation_id,taken_ms,kind,caption,width,height,png) VALUES($c,$t,$k,$cap,$w,$h,$png)",
                ("$c", c.ConversationId), ("$t", Ms(c.TakenUtc)), ("$k", c.Kind), ("$cap", c.Caption), ("$w", c.Width), ("$h", c.Height), ("$png", c.Png));

        public void UpdateCaptureCaption(long id, string caption) =>
            Exec("UPDATE captures SET caption=$c WHERE id=$id", ("$c", caption), ("$id", id));

        public void DeleteCapture(long id) => Exec("DELETE FROM captures WHERE id=$id", ("$id", id));

        public List<CaptureImage> ListCaptures(long conversationId, bool withImage) =>
            Query($"SELECT id,conversation_id,taken_ms,kind,caption,width,height,{(withImage ? "png" : "NULL")} FROM captures WHERE conversation_id=$c ORDER BY taken_ms",
                r => new CaptureImage
                {
                    Id = r.GetInt64(0), ConversationId = r.GetInt64(1), TakenUtc = FromMs(r.GetInt64(2)), Kind = r.GetString(3),
                    Caption = r.GetString(4), Width = r.GetInt32(5), Height = r.GetInt32(6),
                    Png = r.IsDBNull(7) ? Array.Empty<byte>() : (byte[])r.GetValue(7)
                }, ("$c", conversationId));

        // ------------------------------------------------------------------ summaries
        public List<Summary> ListSummaries(long conversationId) =>
            Query("SELECT id,conversation_id,kind,interval_start_ms,interval_end_ms,text,model,created_ms FROM summaries WHERE conversation_id=$c ORDER BY kind, interval_start_ms",
                r => new Summary
                {
                    Id = r.GetInt64(0), ConversationId = r.GetInt64(1), Kind = (SummaryKind)r.GetInt32(2),
                    IntervalStartUtc = FromMs(r.GetValue(3)), IntervalEndUtc = FromMs(r.GetValue(4)),
                    Text = r.GetString(5), Model = r.GetString(6), CreatedUtc = FromMs(r.GetInt64(7))
                }, ("$c", conversationId));

        /// <summary>Replaces all summaries of one kind for a conversation.</summary>
        public void ReplaceSummaries(long conversationId, SummaryKind kind, IEnumerable<Summary> items)
        {
            lock (_lock)
            {
                using var tx = _cn.BeginTransaction();
                _tx = tx;
                try
                {
                Exec("DELETE FROM summaries WHERE conversation_id=$c AND kind=$k", ("$c", conversationId), ("$k", (int)kind));
                foreach (var s in items)
                {
                    s.ConversationId = conversationId; s.Kind = kind;
                    s.Id = Insert("INSERT INTO summaries(conversation_id,kind,interval_start_ms,interval_end_ms,text,model,created_ms) VALUES($c,$k,$s,$e,$t,$m,$now)",
                        ("$c", conversationId), ("$k", (int)kind), ("$s", Db(s.IntervalStartUtc)), ("$e", Db(s.IntervalEndUtc)),
                        ("$t", s.Text), ("$m", s.Model), ("$now", Ms(DateTime.UtcNow)));
                }
                tx.Commit();
                }
                finally { _tx = null; }
            }
        }

        // ------------------------------------------------------------------ search
        public enum SearchScope { Everything, Transcript, Summary }

        public List<SearchHit> Search(string text, SearchScope scope, int limit = 200)
        {
            var hits = new List<SearchHit>();
            if (string.IsNullOrWhiteSpace(text)) return hits;
            if (scope != SearchScope.Summary)
            {
                string sql = HasFts
                    ? @"SELECT s.conversation_id, c.title, c.color, s.id, s.start_ms, snippet(segments_fts, 0, '[', ']', '…', 12)
                        FROM segments_fts f JOIN segments s ON s.id=f.rowid JOIN conversations c ON c.id=s.conversation_id
                        WHERE segments_fts MATCH $q ORDER BY s.start_ms DESC LIMIT $n"
                    : @"SELECT s.conversation_id, c.title, c.color, s.id, s.start_ms, s.text
                        FROM segments s JOIN conversations c ON c.id=s.conversation_id
                        WHERE s.text LIKE $q ORDER BY s.start_ms DESC LIMIT $n";
                hits.AddRange(Query(sql, r => new SearchHit
                {
                    ConversationId = r.GetInt64(0), ConversationTitle = r.GetString(1), Color = r.GetString(2), SegmentId = r.GetInt64(3),
                    TimeUtc = FromMs(r.GetInt64(4)), Snippet = r.GetString(5), Where = "Transcript"
                }, ("$q", HasFts ? FtsQuery(text) : "%" + text + "%"), ("$n", limit)));
            }
            if (scope != SearchScope.Transcript)
            {
                string sql = HasFts
                    ? @"SELECT s.conversation_id, c.title, c.color, COALESCE(s.interval_start_ms, c.started_ms), s.kind, snippet(summaries_fts, 0, '[', ']', '…', 16)
                        FROM summaries_fts f JOIN summaries s ON s.id=f.rowid JOIN conversations c ON c.id=s.conversation_id
                        WHERE summaries_fts MATCH $q LIMIT $n"
                    : @"SELECT s.conversation_id, c.title, c.color, COALESCE(s.interval_start_ms, c.started_ms), s.kind, s.text
                        FROM summaries s JOIN conversations c ON c.id=s.conversation_id
                        WHERE s.text LIKE $q LIMIT $n";
                hits.AddRange(Query(sql, r => new SearchHit
                {
                    ConversationId = r.GetInt64(0), ConversationTitle = r.GetString(1), Color = r.GetString(2),
                    TimeUtc = FromMs(r.GetInt64(3)), Where = r.GetInt32(4) == 1 ? "AI summary" : "Summary", Snippet = r.GetString(5)
                }, ("$q", HasFts ? FtsQuery(text) : "%" + text + "%"), ("$n", limit)));
            }
            return hits.OrderByDescending(h => h.TimeUtc).ToList();
        }

        /// <summary>Turns user text into a safe FTS5 query: every word must appear (prefix match). "quoted phrases" are kept.</summary>
        static string FtsQuery(string input)
        {
            var sb = new StringBuilder();
            var parts = new List<string>();
            bool inQuote = false; var cur = new StringBuilder();
            foreach (char ch in input)
            {
                if (ch == '"') { if (cur.Length > 0) parts.Add((inQuote ? "\"" : "") + cur); cur.Clear(); inQuote = !inQuote; continue; }
                if (!inQuote && char.IsWhiteSpace(ch)) { if (cur.Length > 0) parts.Add(cur.ToString()); cur.Clear(); continue; }
                cur.Append(ch);
            }
            if (cur.Length > 0) parts.Add((inQuote ? "\"" : "") + cur);
            foreach (var p in parts)
            {
                if (sb.Length > 0) sb.Append(' ');
                if (p.StartsWith("\"")) sb.Append('"').Append(p.Substring(1).Replace("\"", "")).Append('"');
                else sb.Append('"').Append(p.Replace("\"", "")).Append("\"*");
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ retention
        public (int audioRows, int conversations) Purge(int audioDays, int conversationDays)
        {
            int a = 0, c = 0;
            lock (_lock)
            {
                if (audioDays > 0)
                {
                    using var cmd = Cmd("DELETE FROM audio WHERE created_ms < $t", new[] { ("$t", (object?)Ms(DateTime.UtcNow.AddDays(-audioDays))) });
                    a = cmd.ExecuteNonQuery();
                }
                if (conversationDays > 0)
                {
                    using var cmd = Cmd("DELETE FROM conversations WHERE started_ms < $t AND ended_ms IS NOT NULL", new[] { ("$t", (object?)Ms(DateTime.UtcNow.AddDays(-conversationDays))) });
                    c = cmd.ExecuteNonQuery();
                }
            }
            if (a > 0 || c > 0) { try { Exec("PRAGMA wal_checkpoint(TRUNCATE); VACUUM;"); } catch { } }
            return (a, c);
        }

        // ------------------------------------------------------------------ conversions
        static byte[] FloatToPcm16(float[] f)
        {
            var b = new byte[f.Length * 2];
            for (int i = 0; i < f.Length; i++)
            {
                float v = f[i] < -1f ? -1f : (f[i] > 1f ? 1f : f[i]);
                short s = (short)(v * 32767);
                b[2 * i] = (byte)s; b[2 * i + 1] = (byte)(s >> 8);
            }
            return b;
        }
        static float[] Pcm16ToFloat(byte[] b)
        {
            var f = new float[b.Length / 2];
            for (int i = 0; i < f.Length; i++) f[i] = (short)(b[2 * i] | (b[2 * i + 1] << 8)) / 32768f;
            return f;
        }
        static byte[] FloatsToBytes(float[] f) { var b = new byte[f.Length * 4]; Buffer.BlockCopy(f, 0, b, 0, b.Length); return b; }
        static float[] BytesToFloats(byte[] b) { var f = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, f, 0, b.Length); return f; }

        public void Dispose() { lock (_lock) _cn.Dispose(); }
    }

    public sealed class WrongPasswordException : Exception
    {
        public WrongPasswordException() : base("The password is not correct (or the database is damaged).") { }
    }

}
