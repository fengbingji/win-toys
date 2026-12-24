using System.Windows.Media;

namespace WinToys.Models
{
    public enum ResultKind
    {
        App,
        Folder,
        SystemAction,
        Calculator,
        Translation,
        AiAnswer,
        AiPrompt,
        AiFavorite,
        Hint
    }

    public enum PowerActionKind
    {
        Sleep,
        Hibernate
    }

    public class FolderEntry
    {
        public string Name { get; set; }
        public string FullPath { get; set; }
        public string SourceLabel { get; set; }
        public int Depth { get; set; }
        public bool IsPriorityRoot { get; set; }
        public string EnglishInitials { get; set; }
        public ImageSource Icon { get; set; }
    }

    public class AppEntry
    {
        public string Name { get; set; }
        public string TargetPath { get; set; }
        public string Arguments { get; set; }
        public string WorkingDirectory { get; set; }
        public string ShortcutPath { get; set; }
        public string SourceLabel { get; set; }
        public string TargetExeName { get; set; }
        public bool IsUwp { get; set; }
        public string AppUserModelId { get; set; }
        public ImageSource Icon { get; set; }

        // Precomputed Pinyin fields for fast matching
        public string[] FullPinyins { get; set; }
        public string[] InitialPinyins { get; set; }
        public string EnglishInitials { get; set; }
    }

    public class SearchResultItem
    {
        public ResultKind Kind { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string BadgeText { get; set; }
        public ImageSource Icon { get; set; }
        public System.Windows.TextWrapping TitleWrapping { get; set; }

        public SearchResultItem()
        {
            TitleWrapping = System.Windows.TextWrapping.NoWrap;
        }

        // Calculator / Translation / AI payloads
        public string CopyOnEnterText { get; set; }
        public string CopyOnClickText { get; set; }
        public string AiQuestionText { get; set; }

        // App payload
        public AppEntry App { get; set; }

        // Folder payload
        public FolderEntry Folder { get; set; }

        // AI Favorite payload
        public WinToys.Services.AiFavoriteItem Favorite { get; set; }

        // System power action payload
        public PowerActionKind? PowerAction { get; set; }
    }
}
