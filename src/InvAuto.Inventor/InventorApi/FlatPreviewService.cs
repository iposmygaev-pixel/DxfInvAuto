using System;
using InvAuto.Core.Preview;
using IO = System.IO;

namespace InvAuto.InventorApi
{
    /// <summary>
    /// Развертки для просмотра перед выгрузкой. DXF пишется тем же способом, что и при выгрузке
    /// (тот же ini), во временную папку-кэш. Пока деталь не изменилась, развертка берётся из кэша
    /// без обращения к транслятору. В кэше лежит DXF до обработки линий гиба — их параметры
    /// применяются при показе и при выгрузке.
    /// </summary>
    public sealed class FlatPreviewService
    {
        private readonly IFlatPatternWriter _writer;
        private readonly FlatPreviewCache _cache;

        public FlatPreviewService(IFlatPatternWriter writer, FlatPreviewCache cache)
        {
            _writer = writer;
            _cache = cache;
        }

        public static string DefaultCacheFolder => IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InvAuto", "FlatCache");

        /// <summary>Только кэш: быстро, без транслятора. NotGenerated — если в кэше нет актуальной развертки.</summary>
        public FlatPreview FromCache(Inventor.PartDocument part)
        {
            string path = CachePath(part);
            if (path == null || !IO.File.Exists(path))
                return FlatPreview.NotGenerated;

            try
            {
                var preview = FlatPreview.Load(path);
                TouchQuietly(path); // используемые развертки не попадают под очистку старых
                return preview;
            }
            catch (Exception ex)
            {
                return FlatPreview.Failed("не удалось прочитать DXF из кэша: " + ex.Message);
            }
        }

        /// <summary>Формирует развертку (DXF в кэш) и загружает её для показа.</summary>
        public FlatPreview Generate(Inventor.PartDocument part)
        {
            if (!(part.ComponentDefinition is Inventor.SheetMetalComponentDefinition definition))
                return FlatPreview.Failed("деталь не листовая");
            if (!definition.HasFlatPattern)
                return FlatPreview.NoFlatPattern;

            // Несохранённую деталь пишем во временный файл вне кэша: дата файла ещё не отражает изменений.
            string path = CachePath(part) ?? IO.Path.Combine(_cache.Folder, "unsaved", Guid.NewGuid().ToString("N") + ".dxf");
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(path));
            string temp = path + ".tmp.dxf";

            _writer.Write(definition, temp);
            if (IO.File.Exists(path))
                IO.File.Delete(path);
            IO.File.Move(temp, path);

            return FlatPreview.Load(path);
        }

        /// <summary>
        /// Кладёт в кэш DXF, только что записанный при выгрузке тем же способом (до обработки линий гиба).
        /// null — если кэш для детали неприменим.
        /// </summary>
        public FlatPreview StoreRaw(Inventor.PartDocument part, string rawDxfPath)
        {
            string path = CachePath(part);
            if (path == null || !IO.File.Exists(rawDxfPath))
                return null;

            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(path));
            IO.File.Copy(rawDxfPath, path, true);
            return FlatPreview.Load(path);
        }

        private static void TouchQuietly(string path)
        {
            try { IO.File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch { /* не критично */ }
        }

        /// <summary>null — кэш для детали неприменим (не сохранена или изменена в Inventor).</summary>
        private string CachePath(Inventor.PartDocument part)
        {
            var document = (Inventor.Document)part;
            string file = part.FullFileName;
            if (string.IsNullOrEmpty(file) || !IO.File.Exists(file) || document.Dirty)
                return null;
            return _cache.PathFor(file, IO.File.GetLastWriteTimeUtc(file), _writer.Signature);
        }
    }
}
