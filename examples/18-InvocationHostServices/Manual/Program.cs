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
            minimumValues: 1,
            maximumValues: 1,
            description: "The name to greet.");
        CommandBuilder root = new CommandBuilder("greet")
        {
            Description = "Greet a name using invocation-local services."
        }.AddPositional(name).SetHandler((context, cancellationToken) =>
        {
            _ = cancellationToken;
            if (!context.TryGetPositionalValue(name, out string? value))
            {
                throw new InvalidOperationException("The validated name is unavailable.");
            }

            _ = context.GetRequiredService<GreetingService>();
            context.StandardOutput.WriteLine(GreetingService.Create(value ?? throw new InvalidOperationException("The validated name is unavailable.")));
            return 0;
        });
        CommandModel model = CommandModel.Create(root, includeStandardHelp: true);

        using StringWriter output = new();
        using StringWriter error = new();
        CliHostOptions options = CliHostOptions.CreateWithServices(
            standardOutput: output,
            standardError: error,
            services: new ExampleServiceProvider());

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
