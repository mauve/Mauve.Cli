using System;
using System.IO;
using System.Threading.Tasks;
using Mauve.Cli.Declarations;
using Mauve.Cli.Invocation;
using Microsoft.Extensions.DependencyInjection;

namespace InvocationHostServices.Declarative;

[CliCommand("greet", IsRoot = true, Description = "Greet a name using invocation-local services.")]
internal sealed partial class GreetCommand([FromKeyedServices("formal")] GreetingService greeting)
{
    [CliArgument(MinimumValues = 0, Description = "The name to greet, or read from standard input.")]
    public string? Name { get; init; }

    [CliHandler]
    internal async Task<int> Run(
        CommandInvocationContext context,
        [FromKeyedServices("stdout")] TextWriter output,
        [FromKeyedServices("stdin")] TextReader input,
        [FromService] GreetingService handlerGreeting)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(handlerGreeting);
        string? name = Name
            ?? await input.ReadLineAsync(context.CancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new CliExitCodeException(64, "A name must be provided as an argument or on standard input.");
        }
        await output.WriteLineAsync(
            greeting.Create(name).AsMemory(),
            context.CancellationToken).ConfigureAwait(false);
        return 0;
    }
}

internal sealed class GreetingService
{
    internal string Create(string name) => $"Hello, {name}.";
}

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        using StringWriter output = new();
        using StringWriter error = new();
        using ServiceProvider services = new ServiceCollection()
            .AddSingleton(new GreetingService())
            .AddKeyedSingleton("formal", new GreetingService())
            .BuildServiceProvider();
        CliHostOptions options = new CliHostOptionsBuilder()
            .WithServices(services)
            .WithStandardOutput(output)
            .WithStandardError(error)
            .WithStandardInput(Console.In)
            .Build();

        int exitCode = await CliInvoker.RunAsync<GreetCommand>(
            args,
            options,
            default).ConfigureAwait(false);
        await Console.Out.WriteAsync(output.ToString()).ConfigureAwait(false);
        await Console.Error.WriteAsync(error.ToString()).ConfigureAwait(false);
        return exitCode;
    }
}
