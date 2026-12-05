using System.IO;
using System.Xml;
using System.Xml.Serialization;

namespace InvAuto.Core.Settings
{
    /// <summary>
    /// Чтение XML без DTD и внешних ссылок. Настройки и библиотека материалов могут прийти от других людей
    /// (импорт XML), а в .NET Framework 4.8 (Inventor 2020–2024) XmlSerializer по умолчанию разбирает DTD:
    /// «бомба» из сущностей подвесила бы Inventor, внешняя сущность прочитала бы чужой файл.
    /// </summary>
    public static class SafeXml
    {
        private static XmlReaderSettings ReaderSettings() => new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true
        };

        public static T Deserialize<T>(Stream stream) where T : class
        {
            using (var reader = XmlReader.Create(stream, ReaderSettings()))
                return (T)new XmlSerializer(typeof(T)).Deserialize(reader);
        }

        public static T Load<T>(string path) where T : class
        {
            using (var stream = File.OpenRead(path))
                return Deserialize<T>(stream);
        }
    }
}
