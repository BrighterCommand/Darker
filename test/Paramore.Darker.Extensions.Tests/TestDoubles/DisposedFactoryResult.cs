namespace Paramore.Darker.Extensions.Tests.TestDoubles
{
    public sealed class DisposedFactoryResult<TTag>(string value)
    {
        public string Value { get; } = value;
    }
}
