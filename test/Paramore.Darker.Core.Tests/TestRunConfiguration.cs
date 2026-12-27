namespace Paramore.Darker.Core.Tests
{
    /// <summary>
    /// Run-wide TUnit settings for this assembly.
    /// </summary>
    public static class TestRunConfiguration
    {
        /// <summary>
        /// Turns off TUnit's HTML report. The reporter registers an
        /// <see cref="System.Diagnostics.ActivityListener"/> on every
        /// <see cref="System.Diagnostics.ActivitySource"/>, including <c>paramore.darker</c>, so while it
        /// is on the tests of the no-listener path can never see a source without a listener.
        /// </summary>
        [Before(TestDiscovery)]
        public static void DisableHtmlReport(BeforeTestDiscoveryContext context) =>
            context.Settings.Reporting.HtmlReportEnabled = false;
    }
}
