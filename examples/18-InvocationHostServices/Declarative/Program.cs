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
    [CliArgument(Description = "The name to greet.")]
    public required string Name { get; init; }

    [CliHandler]
    internal int Run(
        CommandInvocationContext context,
        [FromKeyedServices("stdout")] TextWriter output,
        [FromService] GreetingService handlerGreeting)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(handlerGreeting);
        output.WriteLine(greeting.Create(Name));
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
        CliHostOptions options = CliHostOptions.CreateWithServices(
            standardOutput: output,
            standardError: error,
            services: services);

        int exitCode = await CliInvoker.RunAsync<GreetCommand>(
            args,
            options,
            default).ConfigureAwait(false);
        await Console.Out.WriteAsync(output.ToString()).ConfigureAwait(false);
        await Console.Error.WriteAsync(error.ToString()).ConfigureAwait(false);
        return exitCode;
    }
}
