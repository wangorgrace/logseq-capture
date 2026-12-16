using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using Wox.Plugin;

namespace LogseqCapture.Run
{
    public class Main : IPlugin
    {
        const string IconPath = "Images\\icon.png";
        public static string PluginID => "7f4c2a51-9b3e-4d2a-8c61-3a5e1b0f9d42";
        PluginInitContext _context;

        public string Name => "Logseq Capture";
        public string Description => "Save a thought to your Logseq journal";

        public void Init(PluginInitContext context) { _context = context; }

        public List<Result> Query(Query query)
        {
            var results = new List<Result>();
            var text = (query?.Search ?? "").Trim();
            var hasImage = HasClipboardImage();

            if (text.Length == 0 && !hasImage)
            {
                results.Add(new Result
                {
                    Title = "Type a thought after the keyword...",
                    SubTitle = "e.g. cap buy milk",
                    IcoPath = IconPath,
                    Action = _ => false,
                    Score = 100,
                });
                return results;
            }

            var graphDir = Config.GraphDir();
            if (string.IsNullOrEmpty(graphDir) || !Directory.Exists(graphDir))
            {
                results.Add(new Result
                {
                    Title = "No Logseq graph folder configured",
                    SubTitle = @"Run LogseqCapture.exe once, or set GraphDir in %APPDATA%\LogseqCapture\config.json",
                    IcoPath = IconPath,
                    Action = _ => false,
                    Score = 100,
                });
                return results;
            }

            if (text.Length > 0)
            {
                results.Add(new Result
                {
                    Title = "Save to Logseq: " + text,
                    SubTitle = hasImage ? "Today's journal + clipboard screenshot" : "Today's journal",
                    IcoPath = IconPath,
                    Action = _ => Save(text, hasImage),
                    Score = 100,
                });
            }
            else
            {
                results.Add(new Result
                {
                    Title = "Save clipboard screenshot to Logseq",
                    SubTitle = "Today's journal",
                    IcoPath = IconPath,
                    Action = _ => Save("", true),
                    Score = 100,
                });
            }
            return results;
        }

        bool Save(string text, bool withImage)
        {
            try
            {
                var graphDir = Config.GraphDir();
                if (string.IsNullOrEmpty(graphDir)) return false;

                string asset = null;
                if (withImage) asset = SaveClipboardImage(graphDir);
                if (text.Length == 0 && asset == null) return false;

                CaptureStore.AppendEntry(graphDir, text, asset);
                Notify("Saved to Logseq", text.Length > 0 ? text : "screenshot");
                return true;
            }
            catch (Exception ex)
            {
                Notify("Couldn't save to Logseq", ex.Message);
                return true;
            }
        }

        void Notify(string title, string secondary)
        {
            try { _context?.API?.ShowNotification(title, secondary); }
            catch { }
        }

        static uint _clipSeq;
        static bool _clipHasImage;

        static bool HasClipboardImage()
        {
            var seq = GetClipboardSequenceNumber();
            if (seq != _clipSeq)
            {
                _clipHasImage = RunSta(() => Clipboard.ContainsImage());
                _clipSeq = seq;
            }
            return _clipHasImage;
        }

        static string SaveClipboardImage(string graphDir) => RunSta(() =>
        {
            if (!Clipboard.ContainsImage()) return null;
            using (var img = Clipboard.GetImage())
            {
                if (img == null) return null;
                return CaptureStore.SaveImageBitmap(graphDir, img);
            }
        });

        static T RunSta<T>(Func<T> fn)
        {
            T result = default;
            var thread = new Thread(() => { try { result = fn(); } catch { } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(1000)) return default;
            return result;
        }

        [DllImport("user32.dll")]
        static extern uint GetClipboardSequenceNumber();
    }

    static class Config
    {
        public static string GraphDir()
        {
            try
            {
                var path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "LogseqCapture", "config.json");
                if (!File.Exists(path)) return null;
                using (var doc = JsonDocument.Parse(File.ReadAllText(path)))
                {
                    foreach (var p in doc.RootElement.EnumerateObject())
                        if (p.Name.Equals("GraphDir", StringComparison.OrdinalIgnoreCase))
                            return p.Value.GetString();
                }
            }
            catch { }
            return null;
        }
    }

    static class CaptureStore
    {
        public static string SaveImageBitmap(string graphDir, Image image)
        {
            var assets = Path.Combine(graphDir, "assets");
            Directory.CreateDirectory(assets);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var name = "capture-" + stamp + ".png";
            for (int i = 1; File.Exists(Path.Combine(assets, name)); i++)
                name = "capture-" + stamp + "-" + i + ".png";
            image.Save(Path.Combine(assets, name), ImageFormat.Png);
            return name;
        }

        public static void AppendEntry(string graphDir, string text, string assetFileName)
        {
            text = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (text.Length == 0 && assetFileName == null)
                throw new ArgumentException("Nothing to save.");

            var journals = Path.Combine(graphDir, "journals");
            Directory.CreateDirectory(journals);
            var path = Path.Combine(journals, DateTime.Now.ToString("yyyy_MM_dd") + ".md");

            var sb = new StringBuilder();
            if (File.Exists(path))
            {
                var existing = File.ReadAllText(path);
                if (existing.Length > 0 && !existing.EndsWith("\n")) sb.Append('\n');
            }

            if (text.Length > 0)
            {
                sb.Append("- ").Append(text).Append('\n');
                if (assetFileName != null)
                    sb.Append("  - ![image](../assets/").Append(assetFileName).Append(")\n");
            }
            else
            {
                sb.Append("- ![image](../assets/").Append(assetFileName).Append(")\n");
            }

            File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
