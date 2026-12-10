using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace AmAnh;

internal static class UiText
{
    private static readonly ResourceManager Resources = new("AmAnh.Strings", typeof(UiText).Assembly);
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    internal static bool UseEnglish { get; set; }

    internal static string Get(string key) =>
        Resources.GetString(key, UseEnglish ? English : CultureInfo.InvariantCulture)
        ?? throw new InvalidOperationException($"Missing UI string: {key}");

    internal static string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), arguments);
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class UiStringExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => UiText.Get(key);
}
