namespace AutoHuntTrain.Core.Localization;

internal static partial class L
{
    internal static class Recruitment
    {
        public static readonly LocString Help = new("recruitment.presetsHelp", "Save up to 16 named Hunt recruitment comments. Apply copies the preview into the comment above; it does not enable recruitment or reopening. A ride freezes its comment at Start and uses it for its owned reopens. Changes apply to the next ride. Listings remain normal public parties in The Hunt category.");
        public static readonly LocString Saved = new("recruitment.saved", "Saved recruitment preset");
        public static readonly LocString Apply = new("recruitment.apply", "Apply comment");
        public static readonly LocString Delete = new("recruitment.delete", "Delete preset");
        public static readonly LocString Name = new("recruitment.name", "Preset name");
        public static readonly LocString Save = new("recruitment.save", "Save current comment by name");
        public static readonly LocString Applied = new("recruitment.applied", "Comment applied for the next ride. Recruitment switches are unchanged.");
        public static readonly LocString Deleted = new("recruitment.deleted", "Saved preset deleted. The current comment is unchanged.");
        public static readonly LocString SavedNotice = new("recruitment.savedNotice", "Preset saved. Saving the same name replaces its comment.");
        public static readonly LocString InvalidName = new("recruitment.invalidName", "Use a name of 1 to 40 characters without control characters, supplementary characters or ##.");
        public static readonly LocString EmptyComment = new("recruitment.emptyComment", "Enter a nonempty recruitment comment first.");
        public static readonly LocString Limit = new("recruitment.limit", "16 presets are saved. Replace an existing name or delete a preset first.");
        public static readonly LocString Release = new("changelog.r1800.1", "Added named Hunt Party Finder comment presets with explicit preview and Apply, saved per configuration. The ride freezes the applied comment for its owned reopens; presets never enable recruitment or change party leadership, category or action guards.");
        public static readonly LocString WorkflowRelease = new("changelog.r1800.2", "Added local workflow activity reporting and cooperative acquisition checks for AutoDailyTribes 2.14 or newer, including seasonal runs. Older builds may omit the new gate; missing or unreadable new signals refuse ride, resume and journey acquisition.");
    }
}
