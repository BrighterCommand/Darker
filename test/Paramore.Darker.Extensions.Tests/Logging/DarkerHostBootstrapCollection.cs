using Xunit;

namespace Paramore.Darker.Extensions.Tests.Logging
{
    /// <summary>
    /// Serialises tests that read a provider attached to the shared logger factory, capture
    /// <c>AdoptionDiagnostics</c> warnings through their own container, or re-point
    /// <c>ApplicationLogging.LoggerFactory</c> on purpose. Host tests that do none of these do not belong here.
    /// <para>
    /// See <c>Initializer</c> for the pre-bind rule that decides which static loggers bind to the shared factory.
    /// </para>
    /// </summary>
    [CollectionDefinition("DarkerHostBootstrap", DisableParallelization = true)]
    public sealed class DarkerHostBootstrapCollection
    {
    }
}
