using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using Media = System.Windows.Media;

namespace CodexQuotaTray
{
    // A private font for this UI session. No system installation or global GDI registration.
    internal sealed class LocalFont : IDisposable
    {
        private const string FileName = "原神字体.ttf";
        private readonly PrivateFontCollection _collection = new PrivateFontCollection();
        internal FontFamily DrawingFamily { get; private set; }
        internal Media.FontFamily TextFamily { get; private set; }

        internal static string FindPath()
        {
            var folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            var path = Path.Combine(folder.FullName, "fonts", FileName);
            if (File.Exists(path)) return path;
            if (folder.Parent != null && (folder.Name.Equals("dist", StringComparison.OrdinalIgnoreCase) ||
                folder.Name.Equals("build", StringComparison.OrdinalIgnoreCase)))
            {
                path = Path.Combine(folder.Parent.FullName, "fonts", FileName);
                if (File.Exists(path)) return path;
            }
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CodexMeter", "fonts", FileName);
            return File.Exists(path) ? path : null;
        }

        internal static LocalFont TryLoad(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            LocalFont result = null;
            try
            {
                result = new LocalFont();
                var uri = new Uri(path);
                var family = Media.Fonts.GetFontFamilies(uri).First();
                var face = new Media.Typeface(family, System.Windows.FontStyles.Normal,
                    System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal);
                Media.GlyphTypeface glyphs;
                if (!face.TryGetGlyphTypeface(out glyphs) ||
                    !string.Equals(glyphs.FontUri.LocalPath, path, StringComparison.OrdinalIgnoreCase) ||
                    !"原神字体0123456789%".All(c => glyphs.CharacterToGlyphMap.ContainsKey(c)))
                    throw new InvalidDataException();

                result.TextFamily = family;
                result._collection.AddFontFile(path);
                result.DrawingFamily = result._collection.Families.First();
                if (!result.DrawingFamily.IsStyleAvailable(FontStyle.Regular)) throw new InvalidDataException();
                return result;
            }
            catch (Exception)
            {
                if (result != null) result.Dispose();
                return null;
            }
        }

        public void Dispose()
        {
            if (DrawingFamily != null) DrawingFamily.Dispose();
            _collection.Dispose();
        }
    }
}
