# Build and Development Commands

## Building the Solution

```bash
# Build using the solution filter (excludes MAUI test app)
dotnet build Darker.Filter.slnf

# Build full solution (includes MAUI)
dotnet build Darker.slnx

# Build in Release mode
dotnet build Darker.Filter.slnf -c Release

# Build specific project
dotnet build src/Paramore.Darker/Paramore.Darker.csproj
```

## Running Tests

```bash
# Run all tests
dotnet test --solution Darker.Filter.slnf -c Release --no-build

# Run tests for specific project
dotnet test --project test/Paramore.Darker.Core.Tests/Paramore.Darker.Core.Tests.csproj

# Run tests matching pattern
dotnet test --project test/Paramore.Darker.Core.Tests/Paramore.Darker.Core.Tests.csproj --treenode-filter "/*/*/QueryProcessor*/*"

# Run a single test
dotnet test --project test/Paramore.Darker.Core.Tests/Paramore.Darker.Core.Tests.csproj --treenode-filter "/*/*/QueryProcessorTests/ExecutesQueries"
```

The tests use TUnit on Microsoft.Testing.Platform, which `global.json` selects for `dotnet test`. VSTest's
`--filter` is not supported. The `--treenode-filter` path is `/<assembly>/<namespace>/<class>/<test>`, and
`*` is a wildcard within a segment.

## Running Samples

```bash
# Run the minimal API sample
dotnet run --project samples/SampleMinimalApi/SampleMinimalApi.csproj

# Endpoints:
# GET http://localhost:5000/people - returns all people
# GET http://localhost:5000/people/{id} - returns person name by id
```
