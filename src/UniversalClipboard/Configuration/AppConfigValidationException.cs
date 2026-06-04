namespace UniversalClipboard.Configuration;

public sealed class AppConfigValidationException : InvalidOperationException
{
    public AppConfigValidationException(AppConfigValidationResult result)
        : base(CreateMessage(result))
    {
        Result = result;
    }

    public AppConfigValidationResult Result { get; }

    private static string CreateMessage(AppConfigValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsValid)
        {
            return "App configuration is valid.";
        }

        return "App configuration is invalid: "
            + string.Join("; ", result.Issues.Select(static issue => issue.Message));
    }
}
