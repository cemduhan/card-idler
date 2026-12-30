using System;
using System.IO;
using System.Linq;

namespace CardIdler.Core
{
    /// <summary>Finds the game pictures that Steam has already saved on this PC.</summary>
    public static class IconFiles
    {
        /// <summary>The icon's path, or null when Steam hasn't saved one.</summary>
        public static string Find(string steamFolder, uint appId)
        {
            if (string.IsNullOrEmpty(steamFolder)) return null;
            string cache = Path.Combine(steamFolder, "appcache", "librarycache"), folder = Path.Combine(cache, appId.ToString());
            try
            {
                // The icon is the only picture directly in the game's folder that is named after its SHA-1.
                string icon = Directory.Exists(folder)
                    ? Directory.EnumerateFiles(folder, "*.jpg").FirstOrDefault(f => IsHash(Path.GetFileNameWithoutExtension(f)))
                    : null;
                string old = Path.Combine(cache, appId + "_icon.jpg"); // before Steam gave each game a folder
                return icon ?? (File.Exists(old) ? old : null);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// A larger picture, or null. Takes the first of these names that exists. Steam keeps pictures in the
        /// game's folder or one folder deeper, sometimes both; the newest is the current one.
        /// </summary>
        public static string FindPicture(string steamFolder, uint appId, params string[] names)
        {
            if (string.IsNullOrEmpty(steamFolder)) return null;
            string folder = Path.Combine(steamFolder, "appcache", "librarycache", appId.ToString());
            try
            {
                if (!Directory.Exists(folder)) return null;
                string[] folders = Directory.GetDirectories(folder).Append(folder).ToArray();
                return names.Select(name => folders.Select(f => Path.Combine(f, name)).Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()).FirstOrDefault(found => found != null);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static bool IsHash(string name) { return name.Length == 40 && name.All(Uri.IsHexDigit); }
    }
}