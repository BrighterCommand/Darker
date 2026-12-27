#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */
#endregion
using System.Net;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Mvc.Testing;
using Paramore.Darker.SampleMinimalApi.Tests.TestDoubles;
using SampleMinimalApi.QueryHandlers;
using Shouldly;

namespace Paramore.Darker.SampleMinimalApi.Tests;

/// <summary>
/// The control for <see cref="PeopleTelemetryTests"/>: <c>GetPersonQueryHandler</c> carries no
/// database-span step, so its query span must have no database child. If the recorder reported a
/// database span here, the assertion in the people test would prove nothing.
/// </summary>
[ClassDataSource<WebApplicationFactory<Program>>(Shared = SharedType.Keyed, Key = "SampleMinimalApi")]
[NotInParallel]
public class PersonNameTelemetryTests(WebApplicationFactory<Program> factory)
{
    [Test]
    public async Task When_getting_a_person_without_a_database_span_step_should_emit_a_query_span_with_no_database_span()
    {
        // Arrange
        using var recorder = new DarkerActivityRecorder();
        var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/people/1", TestContext.Current!.Execution.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var querySpan = recorder.QuerySpanFor<GetPersonNameQuery>();
        querySpan.ShouldNotBeNull();
        recorder.DbSpansUnder(querySpan).ShouldBeEmpty();
    }
}
