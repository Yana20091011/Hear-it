using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace EchoLen.Desktop
{
    internal static class PointOcr
    {
        internal static string EnginePath()
        {
            var folders = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tesseract-OCR") }
                .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
            return folders.Where(Path.IsPathRooted).Select(p => Path.Combine(p, "tesseract.exe")).FirstOrDefault(File.Exists);
        }

        internal static string EngineStatus()
        {
            string exe = EnginePath();
            if (exe == null) return "Local OCR needs Tesseract with English language data.";
            try
            {
                using (var proc = Process.Start(new ProcessStartInfo(exe, "--list-langs")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
                {
                    var output = proc.StandardOutput.ReadToEndAsync();
                    var error = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(1900)) { proc.Kill(); return "OCR engine check timed out."; }
                    if (proc.ExitCode != 0) return "OCR engine could not list its languages.";
                    return (output.Result + "\n" + error.Result).Split('\n').Any(line => line.Trim() == "eng")
                        ? "Local English OCR is ready." : "English OCR data is missing. Install eng.traineddata.";
                }
            }
            catch (Exception) { return "OCR engine could not be started."; }
        }

        internal static string SelectText(string tsv, bool oneLine, int x, int y)
        {
            var words = tsv.Split('\n').Select(row => row.TrimEnd('\r').Split(new[] { '\t' }, 12))
                .Where(c => c.Length == 12 && c[0] == "5" && !string.IsNullOrWhiteSpace(c[11]))
                .Select(c => new { Key = string.Join(".", c.Skip(1).Take(4)), Text = c[11],
                    Left = int.Parse(c[6]), Top = int.Parse(c[7]), Width = int.Parse(c[8]), Height = int.Parse(c[9]) });
            if (!oneLine) return string.Join(" ", words.Select(w => w.Text));
            var lines = words.GroupBy(w => w.Key).SelectMany(row =>
            {
                int part = 0, right = int.MinValue / 2;
                return row.OrderBy(w => w.Left).GroupBy(w =>
                {
                    if (w.Left - right > Math.Max(28, 2 * w.Height)) part++;
                    right = w.Left + w.Width;
                    return part;
                }).Select(g => new { Text = string.Join(" ", g.Select(w => w.Text)),
                    Top = g.Min(w => w.Top), Bottom = g.Max(w => w.Top + w.Height),
                    Left = g.Min(w => w.Left), Right = g.Max(w => w.Left + w.Width) });
            }).ToList();
            return lines.OrderBy(l => Math.Max(0, Math.Max(l.Top - y, y - l.Bottom)))
                .ThenBy(l => Math.Max(0, Math.Max(l.Left - x, x - l.Right)))
                .ThenBy(l => Math.Abs(l.Top + l.Bottom - y * 2)).FirstOrDefault()?.Text;
        }

        internal static string Read(System.Windows.Rect bounds, Native.Point point, bool oneLine)
        {
            string exe = EnginePath();
            if (exe == null) throw new InvalidOperationException("Text recognition is unavailable. Install Tesseract OCR.");
            int height = oneLine ? 60 : 260;
            var area = Rectangle.Intersect(Screen.FromPoint(new Point(point.X, point.Y)).Bounds,
                new Rectangle(point.X - 460, point.Y - height / 2, 920, height));
            area.Intersect(Rectangle.FromLTRB((int)Math.Ceiling(bounds.Left), (int)Math.Ceiling(bounds.Top),
                (int)Math.Floor(bounds.Right), (int)Math.Floor(bounds.Bottom)));
            if (area.Width < 8 || area.Height < 8) return null;
            string path = Path.Combine(Path.GetTempPath(), "EchoLen-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (var bitmap = new Bitmap(area.Width, area.Height))
                {
                    using (var graphics = Graphics.FromImage(bitmap))
                        graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
                    using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        bitmap.Save(file, ImageFormat.Png);
                }
                using (var proc = Process.Start(new ProcessStartInfo(exe, "\"" + path + "\" stdout -l eng --psm 6 -c tessedit_create_tsv=1")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
                {
                    var output = proc.StandardOutput.ReadToEndAsync();
                    var errors = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(1900)) { proc.Kill(); proc.WaitForExit(); throw new TimeoutException("Text recognition timed out. Move away and point here again."); }
                    var diagnostic = errors.GetAwaiter().GetResult();
                    if (proc.ExitCode != 0) throw new InvalidOperationException(
                        diagnostic.IndexOf("eng.traineddata", StringComparison.OrdinalIgnoreCase) >= 0 ?
                        "English OCR data could not be loaded." : "The text recognition engine failed.");
                    return SelectText(output.Result, oneLine, point.X - area.Left, point.Y - area.Top);
                }
            }
            finally { File.Delete(path); }
        }
    }
}
