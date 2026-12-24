using System;
using System.Collections.Generic;
using System.Linq;
using EmojiData = Emoji.Wpf.EmojiData;

namespace CorpChatApp.Modules
{
    internal static class EmojiPickerCatalog
    {
        internal const int Columns = 9;

        private static readonly Lazy<Category[]> Catalog = new Lazy<Category[]>(LoadCategories);
        private static readonly List<Entry> Recent = new List<Entry>();

        private static readonly Dictionary<string, string> RussianKeywords = new Dictionary<string, string>
        {
            ["😀"] = "улыбка радость веселье", ["😃"] = "улыбка радость", ["😊"] = "улыбка улыбаться счастье",
            ["🙂"] = "улыбка улыбаться", ["😉"] = "подмигивание", ["😂"] = "смех смеяться слёзы радости",
            ["🤣"] = "смех смеяться ржу", ["😅"] = "смех улыбка пот", ["😍"] = "любовь влюблённость сердце",
            ["😘"] = "поцелуй любовь", ["🥰"] = "любовь сердце", ["😭"] = "плач слёзы грусть",
            ["😢"] = "грусть плач слёзы", ["😡"] = "злость гнев", ["😴"] = "сон спать",
            ["🤔"] = "думать раздумье", ["😎"] = "крутой очки", ["❤️"] = "сердце любовь красное",
            ["💙"] = "сердце любовь синее", ["💚"] = "сердце любовь зелёное", ["💔"] = "сердце разбитое",
            ["👍"] = "лайк нравится палец отлично одобрение", ["👎"] = "дизлайк не нравится палец",
            ["👏"] = "хлопать аплодисменты", ["👋"] = "привет пока рука", ["🙏"] = "спасибо просьба руки",
            ["🔥"] = "огонь пламя", ["🎉"] = "праздник поздравление конфетти",
            ["🎂"] = "торт день рождения", ["☕"] = "кофе чашка", ["🐱"] = "кот кошка",
            ["🐶"] = "собака пёс", ["💻"] = "ноутбук компьютер", ["✅"] = "галочка готово"
        };

        internal static Category[] Categories => Catalog.Value;
        internal static Entry[] GetRecent() => Recent.ToArray();

        internal static void Remember(Entry entry, EmojiData.Emoji emoji)
        {
            Recent.RemoveAll(item => item.Options == entry.Options);
            Recent.Insert(0, new Entry(entry.Options, emoji));
            if (Recent.Count > Columns) Recent.RemoveAt(Columns);
        }

        internal static IEnumerable<Entry> Search(string query)
        {
            string[] words = Normalize(query).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (Category category in Categories)
            {
                foreach (var entry in category.Entries)
                {
                    RussianKeywords.TryGetValue(entry.Text, out string aliases);
                    string common = Normalize(category.Name + " " + aliases);
                    if (entry.Options.Any(emoji => Matches(emoji, common, words))) yield return entry;
                }
            }
        }

        private static bool Matches(EmojiData.Emoji emoji, string common, string[] words)
        {
            string terms = Normalize(emoji.Text + " " + emoji.Name) + " " + common;
            return words.All(terms.Contains);
        }

        private static string Normalize(string text) => text.ToLowerInvariant().Replace('ё', 'е');

        private static Category[] LoadCategories()
        {
            return EmojiData.AllGroups.Where(group => group.Name != "Component" && group.EmojiCount > 0)
                .Select(group => new Category(group))
                .ToArray();
        }

        internal sealed class Category
        {
            internal Category(EmojiData.Group group)
            {
                switch (group.Name)
                {
                    case "Smileys & Emotion": Name = "Смайлики и эмоции"; Icon = "\uE899"; break;
                    case "People & Body": Name = "Люди и жесты"; Icon = "\uE716"; break;
                    case "Animals & Nature": Name = "Животные и природа"; Icon = "\uE8BE"; break;
                    case "Food & Drink": Name = "Еда и напитки"; Icon = "\uEC32"; break;
                    case "Travel & Places": Name = "Путешествия и места"; Icon = "\uE804"; break;
                    case "Activities": Name = "Занятия и спорт"; Icon = "\uE7FC"; break;
                    case "Objects": Name = "Предметы"; Icon = "\uEA80"; break;
                    case "Symbols": Name = "Символы"; Icon = "\uE8D2"; break;
                    case "Flags": Name = "Флаги"; Icon = "\uE7C1"; break;
                    default: Name = group.Name; Icon = group.Icon; break;
                }

                Entries = group.EmojiList
                    .Where(emoji => emoji.Renderable)
                    .GroupBy(emoji => emoji.Text)
                    .Select(matches => new Entry(matches.First()))
                    .ToArray();
            }

            internal Category()
            {
                Name = "Недавние";
                Icon = "\uE823";
            }

            public string Name { get; }
            public string Icon { get; }
            internal Entry[] Entries { get; }
        }

        internal sealed class Entry
        {
            internal Entry(EmojiData.Emoji emoji)
                : this(new[] { emoji }.Concat(emoji.VariationList)
                    .Where(option => option.Renderable)
                    .GroupBy(option => option.Text)
                    .Select(matches => matches.First())
                    .ToArray(), emoji) { }

            internal Entry(EmojiData.Emoji[] options, EmojiData.Emoji display)
            {
                Options = options;
                Display = display;
            }

            internal EmojiData.Emoji[] Options { get; }
            internal EmojiData.Emoji Display { get; }
            public string Name => Display.Name;
            public string Text => Display.Text;
            public bool HasVariants => Options.Length > 1;
        }
    }
}
