using System;
using System.Linq;
using System.Threading.Tasks;
using Mauve.Cli.Declarations;
using Mauve.Cli.Definitions;
using Mauve.Cli.Invocation;
using Mauve.Cli.Parsing;

namespace OptionScope.Declarative;

[CliCommand("deploy", IsRoot = true, Description = "Show deployment settings.")]
[CliChild<ShowCommand>]
internal sealed partial class DeployCommand(GlobalOptions global)
{
    public GlobalOptions Global { get; } = global;

    [CliOption("root-only", Arity = OptionArity.BooleanFlag, Description = "Available only on the root.")]
    public bool RootOnly { get; init; }
}

[CliOptionPack(Title = "Global", Description = "Global deployment settings.")]
internal sealed partial class GlobalOptions
{
    [CliOption(
        "--environment",
        IsRequired = true,
        Scope = Mauve.Cli.Definitions.OptionScope.Inherited,
        Description = "Deployment environment.")]
    public required CliValue<string> Environment { get; init; }
}

[CliCommand("show", Description = "Show the selected environment.")]
internal sealed partial class ShowCommand
{
    [CliOption("brief", Arity = OptionArity.BooleanFlag, Description = "Use brief output.")]
    public bool Brief { get; init; }

    [CliHandler]
    internal int Run(CommandInvocationContext context)
    {
        OptionDefinition environmentOption = context.ParseResult.SelectedPath[0].Options
            .Single(static option => option.Name == "--environment");
        CliValue<string> environment = context.GetOptionValue<string>(environmentOption);
        if (!environment.IsAvailable)
        {
            return 2;
        }

        Console.WriteLine($"Environment: {environment.Value}; brief={Brief}");
        return 0;
    }
}

internal static class Program
{
    private static Task<int> Main(string[] args) => CliInvoker.RunAsync<DeployCommand>(args);
}
