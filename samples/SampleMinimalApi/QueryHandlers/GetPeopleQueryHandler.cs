using Paramore.Darker;
using Paramore.Darker.Logging.Attributes;
using Paramore.Darker.Observability;
using Paramore.Darker.Observability.Attributes;
using Paramore.Darker.Policies.Attributes;
using SampleMinimalApi.Domain;

namespace SampleMinimalApi.QueryHandlers;

public sealed class GetPeopleQuery : IQuery<IReadOnlyDictionary<int, string>>
{
}

public sealed class GetPeopleQueryHandler : QueryHandlerAsync<GetPeopleQuery, IReadOnlyDictionary<int, string>>
{
    [QueryLoggingAttributeAsync(1)]
    [UseResiliencePipelineAttributeAsync(2, DarkerSettings.GeneralPipelineName)]
    // Innermost step: wraps the repository call in a database span, a child of the query span. Inside
    // the retry step, each attempt gets its own database span. DbSystem.Other because the repository is
    // in memory; a real handler names its database, e.g. DbSystem.PostgreSql.
    [QueryDbSpanAttributeAsync(3, DbSystem.Other, "people", "person", "select")]
    public override async Task<IReadOnlyDictionary<int, string>> ExecuteAsync(GetPeopleQuery query,
        CancellationToken cancellationToken = default)
    {
        var repository = new PersonRepository();
        return await repository.GetAll(cancellationToken);
    }
}