using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Paramore.Darker;
using Paramore.Darker.Extensions.DependencyInjection;
using Paramore.Darker.Extensions.Diagnostics;
using Paramore.Darker.Observability.Handlers;
using SampleMinimalApi;
using SampleMinimalApi.Domain;
using SampleMinimalApi.QueryHandlers;

var builder = WebApplication.CreateBuilder(args);

// A Scoped service stands in for something like an EF Core DbContext: one instance per request.
builder.Services.AddScoped<RequestCorrelation>();

// Scoped handlers plus AddDarkerRequestScope() let a handler share the request's Scoped services.
// Register the request scope before the chain, and call ValidatePipelines() last, so the validation
// sees every registration.
builder.Services.AddDarkerRequestScope();
var darker = builder.Services.AddDarker(options => options.HandlerLifetime = ServiceLifetime.Scoped)
    .AddHandlersFromAssemblies(typeof(GetPeopleQuery).Assembly)
    .AddJsonQueryLogging()
    .AddResiliencePipelines(DarkerSettings.ConfigureResiliencePipelines());

// GetPeopleQueryHandler's [QueryDbSpanAttributeAsync] step needs its decorator registered; no Add...()
// call does that for you, and ValidatePipelines() reports it at startup if you forget.
darker.RegisterDecorator(typeof(QueryDbSpanDecoratorAsync<,>));
darker.ValidatePipelines();

// Telemetry: AddDarkerInstrumentation() registers Darker's tracer and subscribes its "paramore.darker"
// ActivitySource (tracing), and records query and database durations from those spans (metrics). Both
// export to the console so you can watch the spans and metrics as you call the endpoints.
// - Call WithMetrics before WithTracing: the tracing call only adds the metrics-from-spans processor if
//   it can already see the metrics registrations.
// - AddAspNetCoreInstrumentation() records the HTTP request span that Darker's query span is a child of.
//   Without it, ASP.NET Core still creates a request activity but leaves it unrecorded, and the default
//   parent-based sampler then drops the Darker spans beneath it, so nothing is exported.
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("SampleMinimalApi"))
    .WithMetrics(metrics => metrics
        .AddDarkerInstrumentation()
        .AddConsoleExporter())
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddDarkerInstrumentation()
        .AddConsoleExporter());

var app = builder.Build();

app.MapGet("/people",
    async (IQueryProcessor queryProcessor) => await queryProcessor.ExecuteAsync(new GetPeopleQuery()));


app.MapGet("/people/{id:int}",
    async (IQueryProcessor queryProcessor, int id) => await queryProcessor.ExecuteAsync(new GetPersonNameQuery(id)));


// Demonstrates the retry pipeline recovering from a transient failure: the handler throws on its
// first attempt and succeeds when the pipeline retries it.
app.MapGet("/flaky",
    async (IQueryProcessor queryProcessor) => await queryProcessor.ExecuteAsync(new GetFlakyResultQuery()));


// Demonstrates the request scope: the endpoint and the handler see the same Scoped RequestCorrelation,
// so the two ids match. Without AddDarkerRequestScope() the handler gets its own scope and they differ.
app.MapGet("/request-scope",
    async (IQueryProcessor queryProcessor, RequestCorrelation correlation) =>
        new
        {
            Endpoint = correlation.Id,
            Handler = await queryProcessor.ExecuteAsync(new GetRequestCorrelationQuery())
        });


app.Run();
public partial class Program;
