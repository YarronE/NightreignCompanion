namespace NightreignCompanion.App;

// The isolated walkthrough can vary its own prompts. It has no file, player
// identity or ability to influence a real outing.
internal enum CoachHelp { Direct, Clue, Independent }

internal static class CoachPreferences
{
    internal const string Topic = "ironeye.spend";
}
