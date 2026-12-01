using System;
using Mauve.Cli.Declarations;
using Mauve.Cli.Definitions;
using Mauve.Cli.Invocation;
using Mauve.Cli.Parsing;

namespace OptionSources.Declarative;

[CliCommand("sources", IsRoot = true, Description = "Print the source of each option.")]
internal sealed partial class SourcesCommand
{
    [CliOption(EnvironmentVariableBinding = EnvironmentVariableBinding.Disabled)]
    public CliValue<string> Mode { get; init; } = new("local");

    [CliOption(EnvironmentVariableName = "SOURCE_REGION")]
    public CliValue<string?> Region { get; init; }

    [CliOption(IsRequired = true, EnvironmentVariableBinding = EnvironmentVariableBinding.Disabled)]
    public required CliValue<string> Profile { get; init; }

    [CliHandler]
    internal int Run()
    {
        Console.WriteLine($"--mode: {Mode.Origin}");
        Console.WriteLine($"--region: {Region.Origin}");
        Console.WriteLine($"--profile: {Profile.Origin}");
        return 0;
    }
}

internal static class Program
{
    private static int Main(string[] args)
        => CliInvoker.Run<SourcesCommand>(args, new CliHostOptions(enableEnvironmentVariables: true));
}
