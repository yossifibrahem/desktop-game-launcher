using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LocalGameLauncher
{
    [DataContract]
    internal sealed class GameEntry
    {
        [DataMember] public string Name { get; set; }
        [DataMember] public string Executable { get; set; }
        [DataMember] public string Cover { get; set; }
    }

    [DataContract]
    internal sealed class LibraryState
    {
        [DataMember] public List<GameEntry> Games { get; set; }
        [DataMember] public LauncherSettings Settings { get; set; }
    }

    internal enum CoverSize
    {
        Medium,
        Small,
        Large
    }

    internal enum AccentColor
    {
        Mint,
        Violet,
        Amber
    }

    [DataContract]
    internal sealed class LauncherSettings
    {
        [DataMember] public CoverSize CoverSize { get; set; }
        [DataMember] public AccentColor AccentColor { get; set; }
        [DataMember] public bool MinimizeOnLaunch { get; set; }
    }

    internal sealed class LibraryStore
    {
        private readonly string directory;
        private readonly string libraryPath;
        private readonly DataContractJsonSerializer serializer =
            new DataContractJsonSerializer(typeof(LibraryState));

        public LibraryStore(string directory)
        {
            this.directory = directory;
            libraryPath = Path.Combine(directory, "library.json");
        }

        public LibraryState Load()
        {
            try
            {
                using (FileStream stream = File.OpenRead(libraryPath))
                {
                    LibraryState state = (LibraryState)serializer.ReadObject(stream);
                    if (state == null || state.Games == null)
                        throw new SerializationException("The game library does not contain a game list.");

                    foreach (GameEntry game in state.Games)
                    {
                        if (game == null || String.IsNullOrWhiteSpace(game.Name) ||
                            String.IsNullOrWhiteSpace(game.Executable))
                            throw new SerializationException("The game library contains an incomplete entry.");
                    }

                    return state;
                }
            }
            catch (FileNotFoundException)
            {
                return new LibraryState { Games = new List<GameEntry>() };
            }
            catch (DirectoryNotFoundException)
            {
                return new LibraryState { Games = new List<GameEntry>() };
            }
        }

        public void Save(IEnumerable<GameEntry> games, LauncherSettings settings)
        {
            Directory.CreateDirectory(directory);
            string temporaryPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new FileStream(temporaryPath, FileMode.CreateNew))
                {
                    serializer.WriteObject(stream, new LibraryState
                    {
                        Games = new List<GameEntry>(games),
                        Settings = settings
                    });
                    stream.Flush(true);
                }

                if (File.Exists(libraryPath))
                    File.Replace(temporaryPath, libraryPath, null);
                else
                    File.Move(temporaryPath, libraryPath);
            }
            finally
            {
                DeleteFile(temporaryPath);
            }
        }

        public string ImportCover(string source)
        {
            string coversDirectory = Path.Combine(directory, "covers");
            Directory.CreateDirectory(coversDirectory);
            using (FileStream stream = File.OpenRead(source))
            {
                BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                    BitmapCacheOption.None);
                string extension;
                if (decoder is PngBitmapDecoder)
                    extension = ".png";
                else if (decoder is JpegBitmapDecoder)
                    extension = ".jpg";
                else
                    throw new InvalidDataException("Choose a PNG or JPEG image.");

                string name = Guid.NewGuid().ToString("N") + extension;
                string destination = Path.Combine(coversDirectory, name);
                try
                {
                    stream.Position = 0;
                    using (FileStream copy = new FileStream(destination, FileMode.CreateNew))
                        stream.CopyTo(copy);
                    ReadImage(destination);
                    return name;
                }
                catch
                {
                    DeleteFile(destination);
                    throw;
                }
            }
        }

        public ImageSource GetCover(string name)
        {
            string path = GetCoverPath(name);
            if (path == null)
                return null;

            try
            {
                return ReadImage(path);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public void RemoveCover(string name)
        {
            string path = GetCoverPath(name);
            if (path != null)
                DeleteFile(path);
        }

        private string GetCoverPath(string name)
        {
            if (String.IsNullOrEmpty(name) || name.Length != 36)
                return null;

            Guid id;
            string extension = name.Substring(32);
            if (!Guid.TryParseExact(name.Substring(0, 32), "N", out id) ||
                (extension != ".jpg" && extension != ".png"))
                return null;

            return Path.Combine(directory, "covers", name);
        }

        private static BitmapSource ReadImage(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            {
                BitmapImage bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 460;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }

        private static void DeleteFile(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed class GameItem
    {
        private static readonly System.Windows.Media.Color[] ArtworkTints =
        {
            ColorConverter("#294E48"),
            ColorConverter("#2F4261"),
            ColorConverter("#49395A"),
            ColorConverter("#554338"),
            ColorConverter("#3C4D35")
        };

        public GameItem(GameEntry entry, LibraryStore store)
        {
            Entry = entry;
            Icon = ReadIcon(entry.Executable);
            Art = store.GetCover(entry.Cover);
            Initial = StringInfo.GetNextTextElement(entry.Name).ToUpperInvariant();
            uint tint = 0;
            foreach (char character in entry.Executable)
                tint = unchecked(tint * 31 + Char.ToUpperInvariant(character));
            ArtworkTint = ArtworkTints[tint % (uint)ArtworkTints.Length];
        }

        public GameEntry Entry { get; private set; }
        public string Name { get { return Entry.Name; } }
        public ImageSource Icon { get; private set; }
        public ImageSource Art { get; private set; }
        public string Initial { get; private set; }
        public System.Windows.Media.Color ArtworkTint { get; private set; }

        private static System.Windows.Media.Color ColorConverter(string hex)
        {
            return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        }

        private static ImageSource ReadIcon(string path)
        {
            try
            {
                using (Icon icon = System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    if (icon == null)
                        return null;

                    BitmapSource bitmap = Imaging.CreateBitmapSourceFromHIcon(icon.Handle,
                        Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bitmap.Freeze();
                    return bitmap;
                }
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
            catch (ExternalException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }

    internal static class GameLauncher
    {
        public static void Start(string executable)
        {
            if (!File.Exists(executable))
                throw new FileNotFoundException("The game executable could not be found.", executable);

            using (Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = Path.GetDirectoryName(executable),
                UseShellExecute = true
            })) { }
        }
    }
}
