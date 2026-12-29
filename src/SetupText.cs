using System.Globalization;

internal static class SetupText
{
    // Use the Windows display language, independent of regional number/date formats.
    internal static bool Chinese
    {
        get { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh"; }
    }

    internal static string Pick(string chinese, string english)
    {
        return Chinese ? chinese : english;
    }
}
