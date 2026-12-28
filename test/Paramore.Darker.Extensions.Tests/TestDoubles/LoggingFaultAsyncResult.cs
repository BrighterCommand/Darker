namespace Paramore.Darker.Extensions.Tests.TestDoubles
{
    // The tag stays: a deliberate-override test needs a closed type that no other test has bound, so that its
    // static logger binds to the throwing factory it installs. Collapsing the tag, or pre-binding this type in
    // Initializer, would make that test pass without checking anything.
    public sealed class LoggingFaultAsyncResult<TTag>
    {
        public LoggingFaultAsyncResult(string? value) => Value = value;

        public string? Value { get; }
    }
}
