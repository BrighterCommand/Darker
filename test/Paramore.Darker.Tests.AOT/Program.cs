// Native-AOT verification harness for Paramore.Darker query logging.
//
// This is a plain console application (not a test-framework host) so that it can be
// published under PublishAot=true while referencing only the product libraries
// — see ADR 0012's "Implementation-time correction (AOT verification harness)".
//
// Each FR11 scenario routine returns 0 on success and non-zero (printing a diff)
// on failure; the process exits with the first non-zero result so a failed
// scenario fails the AOT verification.

using Paramore.Darker.Tests.AOT.Scenarios;

var case1 = await Case1PropertyBearingJson.RunAsync();
if (case1 != 0)
    return case1;

var case2 = await Case2CycleBearingNoThrow.RunAsync();
if (case2 != 0)
    return case2;

return await Case3FallbackRunsWhenOnlyExecuteIsRooted.RunAsync();
