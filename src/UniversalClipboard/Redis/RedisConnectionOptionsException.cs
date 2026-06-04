namespace UniversalClipboard.Redis;

public enum RedisConnectionOptionsIssueCode
{
    RedisEndpointRequired,
    RedisEndpointInvalid,
    RedisAccessKeyMissing
}

public sealed class RedisConnectionOptionsException : InvalidOperationException
{
    public RedisConnectionOptionsException(
        RedisConnectionOptionsIssueCode code,
        string message)
        : base(message)
    {
        Code = code;
    }

    public RedisConnectionOptionsIssueCode Code { get; }
}
