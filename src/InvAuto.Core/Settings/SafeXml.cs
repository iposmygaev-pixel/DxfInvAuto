using System.IO;
using System.Text;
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

        /// <summary>
        /// Удаляет символы, недопустимые в XML 1.0 (управляющие, одиночные суррогаты, U+FFFE/U+FFFF);
        /// \v (разрыв строки из Word) становится переносом строки. С такими символами XmlSerializer не сохраняет
        /// файл, а Excel «восстанавливает» книгу.
        /// </summary>
        public static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            StringBuilder sb = null;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool ok;
                if (char.IsHighSurrogate(c))
                    ok = i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
                else if (char.IsLowSurrogate(c))
                    ok = i > 0 && char.IsHighSurrogate(text[i - 1]);
                else
                    ok = c == '\t' || c == '\n' || c == '\r' || (c >= 0x20 && c != '\uFFFE' && c != '\uFFFF');

                if (ok)
                    sb?.Append(c);
                else if (sb == null)
                    sb = new StringBuilder(text, 0, i, text.Length);
                if (!ok && c == '\v')
                    sb.Append('\n'); // разрыв строки из Word — перенос строки
            }
            return sb?.ToString() ?? text;
        }

        public static T Load<T>(string path) where T : class
        {
            using (var stream = File.OpenRead(path))
                return Deserialize<T>(stream);
        }
    }
}
