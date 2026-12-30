using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MemGuard.Core
{
    /// <summary>Thread-safe file + in-memory ring logger with size-based rotation.</summary>
    internal sealed class Logger
    {
        private readonly object _sync = new object();
        private readonly string _path;
        private readonly long _maxBytes;
        private readonly List<string> _ring = new List<string>();
        private const int RingCapacity = 1200;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public Logger(string path, long maxBytes = 2 * 1024 * 1024)
        {
            _path = path;
            _maxBytes = maxBytes > 4096 ? maxBytes : 2 * 1024 * 1024;
            LoadExistingTail();
        }

        public string FilePath { get { return _path; } }

        public void Info(string message) { Write("INFO", message); }
        public void Warn(string message) { Write("WARN", message); }
        public void Error(string message) { Write("ERROR", message); }

        public void Write(string level, string message)
        {
            string line = string.Format(CultureInfo.InvariantCulture, "[{0:yyyy-MM-dd HH:mm:ss}] [{1}] {2}", DateTime.Now, level, OneLine(message));
            lock (_sync)
            {
                _ring.Add(line);
                if (_ring.Count > RingCapacity) _ring.RemoveRange(0, _ring.Count - RingCapacity);
                try
                {
                    string dir = Path.GetDirectoryName(_path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    RotateIfNeeded();
                    File.AppendAllText(_path, line + "\r\n", Utf8NoBom);
                }
                catch
                {
                    // Logging must never break the guard.
                }
            }
        }

        public string[] GetTail(int maxLines)
        {
            lock (_sync)
            {
                if (maxLines <= 0) return new string[0];
                int count = Math.Min(maxLines, _ring.Count);
                string[] result = new string[count];
                _ring.CopyTo(_ring.Count - count, result, 0, count);
                return result;
            }
        }

        private void RotateIfNeeded()
        {
            try
            {
                if (!File.Exists(_path)) return;
                FileInfo fi = new FileInfo(_path);
                if (fi.Length < _maxBytes) return;
                string old = _path + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(_path, old);
            }
            catch { }
        }

        private void LoadExistingTail()
        {
            try
            {
                if (!File.Exists(_path)) return;
                FileInfo fi = new FileInfo(_path);
                if (fi.Length > _maxBytes * 2) return;
                string[] lines = File.ReadAllLines(_path, Encoding.UTF8);
                int start = Math.Max(0, lines.Length - 300);
                for (int i = start; i < lines.Length; i++)
                {
                    if (!string.IsNullOrEmpty(lines[i])) _ring.Add(lines[i]);
                }
            }
            catch { }
        }

        private static string OneLine(string message)
        {
            if (message == null) return string.Empty;
            string s = message.Replace("\r\n", " | ").Replace("\n", " | ").Replace("\r", " | ");
            if (s.Length > 1800) s = s.Substring(0, 1800) + "...";
            return s;
        }
    }
}
