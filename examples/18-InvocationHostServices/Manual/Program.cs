using System;
using System.IO;
using System.Threading.Tasks;
using Mauve.Cli.Definitions;
using Mauve.Cli.Invocation;

namespace InvocationHostServices.Manual;

internal sealed class GreetingService
{
    internal static string Create(string name) => $"Hello, {name}.";
}

internal sealed class ExampleServiceProvider : IServiceProvider
{
    private readonly GreetingService _greeting = new();

    public object? GetService(Type serviceType) =>
        serviceType == typeof(GreetingService) ? _greeting : null;
}

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        PositionalDefinition name = new(
            "name",
            typeof(string),
            minimumValues: 0,
            maximumValues: 1,
            allowsNull: true,
            description: "The name to greet, or read from standard input.");
        CommandBuilder root = new CommandBuilder("greet")
        {
            Description = "Greet a name using invocation-local services."
        }.AddPositional(name).SetTaskHandlerWithExitCode(async (context, cancellationToken) =>
        {
            _ = context.TryGetPositionalValue(name, out string? value);
            value ??= await context.StandardInput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new CliExitCodeException(64, "A name must be provided as an argument or on standard input.");
            }

            _ = context.GetRequiredService<GreetingService>();
            await context.StandardOutput.WriteLineAsync(
                GreetingService.Create(value).AsMemory(),
                cancellationToken).ConfigureAwait(false);
            return 0;
        });
        CommandModel model = CommandModel.Create(root, includeStandardHelp: true);

        using StringWriter output = new();
        using StringWriter error = new();
        CliHostOptions options = new CliHostOptionsBuilder()
            .WithServices(new ExampleServiceProvider())
            .WithStandardOutput(output)
            .WithStandardError(error)
            .WithStandardInput(Console.In)
            .Build();

        int exitCode = await CliInvoker.RunAsync(
            model,
            args,
            options,
            default).ConfigureAwait(false);
        await Console.Out.WriteAsync(output.ToString()).ConfigureAwait(false);
        await Console.Error.WriteAsync(error.ToString()).ConfigureAwait(false);
        return exitCode;
    }
}
