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

        internal static string Read(System.Windows.Rect bounds, Native.Point point, bool oneLine)
        {
            string exe = EnginePath();
            if (exe == null) return null;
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
                using (var proc = Process.Start(new ProcessStartInfo(exe, "\"" + path + "\" stdout -l eng --psm 6")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
                {
                    var output = proc.StandardOutput.ReadToEndAsync();
                    var errors = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(1900)) { proc.Kill(); proc.WaitForExit(); return null; }
                    var diagnostic = errors.GetAwaiter().GetResult();
                    if (proc.ExitCode != 0) throw new InvalidOperationException("OCR failed: " + diagnostic);
                    var lines = output.GetAwaiter().GetResult().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length == 0) return null;
                    return oneLine ? lines[lines.Length / 2] : string.Join(" ", lines);
                }
            }
            finally { File.Delete(path); }
        }
    }
}
