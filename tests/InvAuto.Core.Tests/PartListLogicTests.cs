using System.Globalization;
using InvAuto.Core.SheetMetal;
using Xunit;

namespace InvAuto.Core.Tests
{
    /// <summary>Логика списка деталей, вынесенная из окна: поиск, тексты состояния, выделение, сортировка, число изделий.</summary>
    public class PartListLogicTests
    {
        [Theory]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData("   ", true)]
        [InlineData("опора", true)]          // регистр не важен
        [InlineData("  ОПОРА  ", true)]      // пробелы по краям отбрасываются
        [InlineData("09г2с", true)]          // ищется в любом поле
        [InlineData("кронштейн", false)]
        public void Search_MatchesAnyFieldIgnoringCase(string query, bool expected)
        {
            Assert.Equal(expected, PartSearch.Matches(query, new[] { "Опора-01", null, "Сталь 09Г2С" }));
        }

        [Fact]
        public void Search_NoValues_OnlyEmptyQueryMatches()
        {
            Assert.True(PartSearch.Matches("", null));
            Assert.False(PartSearch.Matches("x", null));
            Assert.False(PartSearch.Matches("x", new string[0]));
        }

        [Fact]
        public void Counter_ShowsVisibleOnlyWhenFiltered()
        {
            Assert.Equal("В списке 5 · отмечено 2", PartListText.Counter(5, 2, 5));
            Assert.Equal("В списке 5 · отмечено 2 · показано 3", PartListText.Counter(5, 2, 3));
        }

        [Fact]
        public void Added_ExplainsWhatHappened()
        {
            Assert.Equal("В «Рама» нет листовых деталей", PartListText.Added("Рама", 0, 0, 0));
            Assert.Equal("Детали из «Рама» уже в списке (3)", PartListText.Added("Рама", 3, 0, 3));
            Assert.Equal("Добавлено в список из «Рама»: 2", PartListText.Added("Рама", 2, 2, 0));
            Assert.Equal("Добавлено в список из «Рама»: 2, уже были в списке: 1", PartListText.Added("Рама", 3, 2, 1));
        }

        [Fact]
        public void Structure_MentionsMissingFlatsAndHintForEmptyList()
        {
            Assert.Equal("Листовых деталей в изделии: 4", PartListText.Structure(4, 0, false));
            Assert.Equal("Листовых деталей в изделии: 4, без развертки: 1", PartListText.Structure(4, 1, false));
            Assert.EndsWith("двойной щелчок по узлу дерева добавляет его детали в список", PartListText.Structure(4, 0, true));
        }

        [Fact]
        public void FlatsGenerated_ReportsFailuresAndCancel()
        {
            Assert.Equal("Сформировано разверток: 3", PartListText.FlatsGenerated(3, 0, false));
            Assert.Contains("ошибок: 2", PartListText.FlatsGenerated(1, 2, false));
            Assert.EndsWith(" · остановлено", PartListText.FlatsGenerated(1, 0, true));
        }

        [Fact]
        public void Restored_MentionsMissingParts()
        {
            Assert.Equal("Восстановлен сохранённый список: 5 дет.", PartListText.Restored(5, 0));
            Assert.Equal("Восстановлен сохранённый список: 5 дет. Больше нет в сборке: 2.", PartListText.Restored(5, 2));
        }

        [Theory]
        [InlineData(new[] { "b" }, 4, 1)]           // удалили вторую — выделяется следующая, ставшая второй
        [InlineData(new[] { "e" }, 4, 3)]           // удалили последнюю — выделяется новая последняя
        [InlineData(new[] { "d", "b" }, 3, 1)]      // несколько — по первой из удалённых в списке
        [InlineData(new[] { "a", "b", "c", "d", "e" }, 0, -1)] // удалили всё — выделять нечего
        [InlineData(new[] { "x" }, 5, -1)]          // удаляемой строки не было среди видимых
        public void Selection_AfterRemoval_LikeExplorer(string[] removed, int remaining, int expected)
        {
            var before = new[] { "a", "b", "c", "d", "e" };
            Assert.Equal(expected, ListSelection.AfterRemoval(before, removed, remaining));
        }

        [Fact]
        public void FlatSizeKey_SortsByLongerSideThenShorter_NoFlatIsNull()
        {
            Assert.Null(PartSortKeys.FlatSize(0, 0));
            double a = PartSortKeys.FlatSize(100, 300).Value;  // 300 × 100
            double b = PartSortKeys.FlatSize(300, 200).Value;  // 300 × 200
            double c = PartSortKeys.FlatSize(250, 249).Value;  // 250 × 249
            Assert.True(c < a);   // меньшая большая сторона — раньше
            Assert.True(a < b);   // при равной большей — по меньшей
            Assert.Equal(PartSortKeys.FlatSize(100, 300), PartSortKeys.FlatSize(300, 100)); // ориентация не важна
        }

        [Theory]
        [InlineData("1", true, 1)]
        [InlineData(" 25 ", true, 25)]
        [InlineData("100000", true, 100000)]
        [InlineData("100001", false, 0)]
        [InlineData("0", false, 0)]
        [InlineData("-3", false, 0)]
        [InlineData("2,5", false, 0)]
        [InlineData("", false, 0)]
        [InlineData(null, false, 0)]
        public void ProductQuantity_AcceptsWholeNumbersInRange(string text, bool ok, int value)
        {
            Assert.Equal(ok, ProductQuantity.TryParse(text, CultureInfo.CurrentCulture, out int parsed));
            if (ok)
                Assert.Equal(value, parsed);
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(-5, 1)]
        [InlineData(7, 7)]
        [InlineData(int.MaxValue, ProductQuantity.Max)]
        public void ProductQuantity_NormalizeKeepsRange(int stored, int expected) =>
            Assert.Equal(expected, ProductQuantity.Normalize(stored));
    }
}
