using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Mauve.Cli.Conversion;
using Mauve.Cli.Definitions;
using Mauve.Cli.Documentation;
using Mauve.Cli.Help;
using Mauve.Cli.Invocation;
using Mauve.Cli.Parsing;
using Mauve.Cli.Validation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MSTestMetadata = Mauve.Governance.Testing.MSTest.Metadata;

namespace Mauve.Cli.Generators.Tests;

[TestClass]
public sealed class CliModelGeneratorTests
{
    private const string _validDeclaration = """
        using Mauve.Cli.Declarations;
        using Mauve.Cli.Definitions;
        using Mauve.Cli.Invocation;
        using System.Threading;

        namespace GeneratorFixture;

        [CliCommand("tool", IsRoot = true)]
        [CliChild<Child>]
        public partial class Root
        {
        }

        [CliCommand("copy", Aliases = ["c"])]
        public partial class Child
        {
            [CliOption(IsRequired = true)]
            public int Count { get; init; }

            [CliArgument]
            public string File { get; init; }

            [CliHandler]
            private int Run(CancellationToken cancellationToken) => Count + File.Length;
        }
        """;

    public required TestContext TestContext { get; set; }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-009")]
    public async Task Generate_BindsValuesWithProvenance()
    {
        const string declaration = """
            using System.Collections.Generic;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;
            using Mauve.Cli.Parsing;
            using Mauve.Cli.Validation;

            namespace WrappedFixture;
            [CliCommand(IsRoot = true)]
            public partial class Root(Pack pack)
            {
                [CliOption] [CliRange(1, 10)] public CliValue<int> Count { get; init; } = new(3);
                [CliOption] public CliValue<int> Missing { get; init; }
                [CliOption(Arity = OptionArity.OptionalScalar, BareValuePolicy = BareValuePolicy.Null)]
                public CliValue<string?> Bare { get; init; }
                [CliOption(Arity = OptionArity.RepeatedSingleCollection)]
                public CliValue<IReadOnlyList<string>> Tags { get; init; }
                [CliArgument] public CliValue<string> File { get; init; }
                [CliArgument(MinimumValues = 0)] public CliValue<IReadOnlyList<string>> Rest { get; init; }
                [CliCrossValidator]
                private static ValueValidationOutcome Check(CliValue<int> count)
                    => count.Origin == ValueOrigin.Explicit && count.Value == 9
                        ? ValueValidationOutcome.FailureForParameter("explicit.nine", 0)
                        : ValueValidationOutcome.Success;
                [CliHandler]
                private int Run()
                {
                    if (!Count.IsAvailable || Missing.IsAvailable || Missing.Origin != ValueOrigin.Absent
                        || File.Origin != ValueOrigin.Explicit || !File.IsAvailable
                        || pack.Name.Origin != ValueOrigin.Environment || pack.Name.Value != "env"
                        || !Rest.IsAvailable || Rest.Value.Count != 1
                        || !Tags.IsAvailable || Tags.Value.Count != 2
                        || !Bare.IsAvailable || Bare.Value is not null || Bare.Presence != ValuePresence.Bare)
                        return -1;
                    return Count.Origin == ValueOrigin.Default && Count.Value == 3 && Count.TokenIndices.Count == 0 ? 1
                        : Count.Origin == ValueOrigin.Explicit && Count.Value == 4 && Count.TokenIndices.Count > 0 ? 2 : -2;
                }
            }
            [CliOptionPack]
            public partial class Pack
            {
                [CliOption(EnvironmentVariableName = "WRAPPED_NAME")]
                public CliValue<string> Name { get; init; } = new("fallback");
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type root = EmitAndLoad(generated.OutputCompilation).GetType("WrappedFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        CliHostOptions options = new(enableEnvironmentVariables: true,
            environmentVariableLookup: static name => name == "WRAPPED_NAME" ? "env" : null);
        string[] input = ["--bare", "--tags=a", "--tags=b", "file", "other"];
        InvocationResult defaults = await new CliInvoker().InvokeAsync(model, input, options, TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult supplied = await new CliInvoker().InvokeAsync(model, ["--count=4", .. input], options, TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult invalid = await new CliInvoker().InvokeAsync(model, ["--count=11", .. input], options, TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult cross = await new CliInvoker().InvokeAsync(model, ["--count=9", .. input], options, TestContext.CancellationToken).ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, defaults.Outcome, string.Join(" | ", defaults.ParseResult!.FormatDiagnostics()));
        Assert.AreEqual(1, defaults.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, supplied.Outcome);
        Assert.AreEqual(2, supplied.ExitCode);
        Assert.AreEqual("range.invalid", invalid.ParseResult!.Diagnostics[0].FailureCode);
        Assert.AreEqual("explicit.nine", cross.ParseResult!.Diagnostics[0].FailureCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-009")]
    public async Task Generate_UsesUnderlyingTypesForWrappedDefaultsAndConverters()
    {
        const string declaration = """
            using System.Globalization;
            using Mauve.Cli.Conversion;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Parsing;
            namespace WrappedDefaultsFixture;
            public sealed class Hex : ICliValueConverter<int>
            {
                public static ValueConversion<int> Convert(string value, ConversionContext context)
                    => int.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int result)
                        ? ValueConversion.FromValue(result) : ValueConversion.Failure<int>("invalid.hex");
            }
            [CliCommand(IsRoot = true)]
            public partial class Root
            {
                [CliOption] [CliConverter<Hex>] public CliValue<int> Number { get; init; }
                [CliOption] public CliValue<bool> Flag { get; init; }
                [CliOption] public CliValue<string?> Text { get; init; } = new(null);
                [CliArgument(MinimumValues = 0)] public CliValue<int> Position { get; init; } = new(7);
                [CliHandler]
                private int Run()
                    => !Number.IsAvailable && Flag.Origin == ValueOrigin.Default
                        && Text.IsAvailable && Text.Value is null && Text.Origin == ValueOrigin.Default
                        && Position.Origin == ValueOrigin.Default && Position.Value == 7 ? 1
                    : Number.IsAvailable && Number.Value == 16 && Flag.Value
                        && Flag.Origin == ValueOrigin.Explicit && Position.Value == 8
                        && Position.Origin == ValueOrigin.Explicit ? 2 : -1;
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type root = EmitAndLoad(generated.OutputCompilation).GetType("WrappedDefaultsFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        InvocationResult defaults = await new CliInvoker().InvokeAsync(model, [], TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult explicitValues = await new CliInvoker().InvokeAsync(model, ["--number=10", "--flag", "8"], TestContext.CancellationToken).ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, defaults.Outcome, string.Join(" | ", defaults.ParseResult!.FormatDiagnostics()));
        Assert.AreEqual(1, defaults.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, explicitValues.Outcome);
        Assert.AreEqual(2, explicitValues.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-009")]
    public void Generate_RejectsInvalidValueWrappers()
    {
        string[] declarations =
        [
            "[CliOption] public CliValue<CliValue<int>> Value { get; init; }",
            "[CliOption] public CliValue<System.Collections.Generic.IReadOnlyList<CliValue<int>>> Value { get; init; }",
            "[CliOption] public CliValue<int>? Value { get; init; }",
            "[CliOption] public CliValue<int> Value { get; init; } = new(System.DateTime.Now.Year);",
            "[CliOption] public CliValue<bool> Value { get; init; } = new(true);",
            "[CliOption] [CliLength(1, 2)] public CliValue<int> Value { get; init; }"
        ];
        foreach (string declaration in declarations)
        {
            GeneratorResult generated = Generate("""
                using Mauve.Cli.Declarations;
                using Mauve.Cli.Parsing;
                [CliCommand(IsRoot = true)] public partial class Root {
                """ + declaration + "}");
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
            Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
                generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }

        GeneratorResult converter = Generate("""
            using Mauve.Cli.Conversion;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Parsing;
            public sealed class TextConverter : ICliValueConverter<string>
            {
                public static ValueConversion<string> Convert(string value, ConversionContext context)
                    => ValueConversion.FromValue(value);
            }
            [CliCommand(IsRoot = true)] public partial class Root {
                [CliOption] [CliConverter<TextConverter>] public CliValue<int> Value { get; init; }
            }
            """);
        Assert.IsTrue(converter.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
        Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
            converter.RunResult.Results.SelectMany(static result => result.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-008")]
    public async Task Generate_RegistersValidationRulesAndCrossValueTargets()
    {
        const string declaration = """
            using System;
            using System.Collections.Generic;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Validation;

            namespace ValidationFixture;
            [CliCommand(IsRoot = true)]
            public partial class Root(Pack pack)
            {
                [CliOption] [CliRange(1, 10)] public int Count { get; init; } = 3;
                [CliOption] [CliRange("0.25", "0.75")] public decimal Ratio { get; init; } = 0.5m;
                [CliOption] [CliMinValue(1)] [CliMaxValue(10)] public int? Bound { get; init; }
                [CliOption] [CliMinLength(2)] [CliMaxLength(5)] public string? Name { get; init; }
                [CliOption] [CliRange("2026-03-01", "2026-06-30")] public DateOnly? Date { get; init; }
                [CliOption] [CliRange("08:00", "18:00")] public TimeOnly? Time { get; init; }
                [CliOption] [CliRange("2026-01-01T00:00Z", "2026-12-31T23:59Z")] public DateTimeOffset? Timestamp { get; init; }
                [CliOption] [CliRange("00:01:00", "01:00:00")] public TimeSpan? Duration { get; init; }
                [CliOption(IsRequired = true)] [CliLength(2, 5, Target = CliValidationTarget.Items)]
                [CliValidator<TagRule>(Target = CliValidationTarget.Items)]
                public required IReadOnlyList<string> Tags { get; init; }
                [CliCrossValidator]
                private static ValueValidationOutcome Check(int count, string mode)
                    => count > 5 && mode == "fast"
                        ? ValueValidationOutcome.FailureForParameter("cross.invalid", 1, message: "Fast mode requires a count of at most 5.")
                        : ValueValidationOutcome.Success;
                [CliHandler] private int Run() => Count + pack.Mode.Length + Tags.Count;
            }
            [CliOptionPack] public partial class Pack
            {
                [CliOption] [CliAllowedValues("slow", "fast")] public string Mode { get; init; } = "slow";
            }
            public sealed class TagRule : ICliValidator<string>
            {
                public static ValueValidationOutcome Validate(string? value, ValidationContext context)
                    => value == "bad" ? throw new CliValidationException(ValueValidationOutcome.Failure("tag.bad", "This tag is reserved."))
                        : ValueValidationOutcome.Success;
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type root = EmitAndLoad(generated.OutputCompilation).GetType("ValidationFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        ParseResult item = new CliParser().Parse(model, ["--tags=good", "--tags", "bad"]);
        ParseResult cross = new CliParser().Parse(model, ["--tags=good", "--count=6", "--mode=fast"]);
        ParseResult fractional = new CliParser().Parse(model, ["--tags=good", "--ratio=0.8"]);
        ParseResult below = new CliParser().Parse(model, ["--tags=good", "--bound=0"]);
        ParseResult above = new CliParser().Parse(model, ["--tags=good", "--bound=11"]);
        ParseResult shortName = new CliParser().Parse(model, ["--tags=good", "--name=x"]);
        ParseResult earlyDate = new CliParser().Parse(model, ["--tags=good", "--date=2026-02-01"]);
        ParseResult earlyTime = new CliParser().Parse(model, ["--tags=good", "--time=07:00"]);
        ParseResult earlyTimestamp = new CliParser().Parse(model, ["--tags=good", "--timestamp=2025-12-31T23:59Z"]);
        ParseResult shortDuration = new CliParser().Parse(model, ["--tags=good", "--duration=00:00:10"]);
        InvocationResult valid = await new CliInvoker().InvokeAsync(model, ["--tags=good"], TestContext.CancellationToken).ConfigureAwait(false);

        Assert.AreEqual("tag.bad", item.Diagnostics[0].FailureCode);
        Assert.AreEqual(2, item.Diagnostics[0].ValueTokenIndex);
        Assert.Contains("Item 2: This tag is reserved.", item.Diagnostics[0].ToString(), StringComparison.Ordinal);
        Assert.AreEqual("cross.invalid", cross.Diagnostics[0].FailureCode);
        Assert.AreEqual(2, cross.Diagnostics[0].ValueTokenIndex);
        Assert.Contains("Fast mode requires a count of at most 5.", cross.Diagnostics[0].ToString(), StringComparison.Ordinal);
        Assert.AreEqual("range.invalid", fractional.Diagnostics[0].FailureCode);
        Assert.AreEqual("minimum.invalid", below.Diagnostics[0].FailureCode);
        Assert.AreEqual("maximum.invalid", above.Diagnostics[0].FailureCode);
        Assert.AreEqual("length.invalid", shortName.Diagnostics[0].FailureCode);
        Assert.AreEqual("range.invalid", earlyDate.Diagnostics[0].FailureCode);
        Assert.AreEqual("range.invalid", earlyTime.Diagnostics[0].FailureCode);
        Assert.AreEqual("range.invalid", earlyTimestamp.Diagnostics[0].FailureCode);
        Assert.AreEqual("range.invalid", shortDuration.Diagnostics[0].FailureCode);
        Assert.AreEqual(InvocationOutcome.Completed, valid.Outcome);
        Assert.AreEqual(8, valid.ExitCode);

        GeneratorResult edited = Generate(declaration.Replace("CliRange(1, 10)", "CliRange(1, 9)", StringComparison.Ordinal));
        AssertNoErrors(edited);
        Assert.AreNotEqual(
            generated.RunResult.Results.SelectMany(static run => run.GeneratedSources)
                .First(static source => source.SourceText.ToString().Contains("Range<", StringComparison.Ordinal)).SourceText.ToString(),
            edited.RunResult.Results.SelectMany(static run => run.GeneratedSources)
                .First(static source => source.SourceText.ToString().Contains("Range<", StringComparison.Ordinal)).SourceText.ToString());
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-008")]
    public void Generate_RejectsInvalidValidationDeclarations()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root
            {
                [CliOption] RULE public int Count { get; init; } = 3;
            }
            """;
        foreach (string rule in new[]
        {
            "[CliRange(10, 1)]",
            "[CliRange(\"bad\", \"2\")]",
            "[CliRange(\"0.5\", \"1.5\")]",
            "[CliMinValue(10)] [CliMaxValue(1)]",
            "[CliLength(1, 5)]",
            "[CliAllowedValues(\"one\", \"one\")]",
            "[CliNotEmpty(Target = CliValidationTarget.Items)]"
        })
        {
            GeneratorResult generated = Generate(declaration.Replace("RULE", rule, StringComparison.Ordinal));
            Assert.IsTrue(generated.RunResult.Diagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"), rule);
            Assert.IsEmpty(generated.RunResult.Results.SelectMany(static run => run.GeneratedSources)
                .Where(static source => source.SourceText.ToString().Contains("CreateModel", StringComparison.Ordinal)));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-008")]
    public void Generate_ValidationDiagnosticsMatchEquivalentExplicitModel()
    {
        const string declaration = """
            using System.Collections.Generic;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Validation;

            namespace ValidationParityFixture;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root
            {
                [CliOption(IsRequired = true)] [CliRange(1, 10)]
                public int Count { get; init; }

                [CliOption] [CliLength(2, 5, Target = CliValidationTarget.Items)]
                [CliValidator<TagRule>(Target = CliValidationTarget.Items)]
                public IReadOnlyList<string> Tags { get; init; }

                [CliOption(IsRequired = true)]
                public string Mode { get; init; }

                [CliCrossValidator]
                private static ValueValidationOutcome Check(int count, string mode)
                    => count > 5 && mode == "fast"
                        ? ValueValidationOutcome.FailureForParameter(
                            "cross.invalid", 1, message: "Fast mode requires a count of at most 5.")
                        : ValueValidationOutcome.Success;
            }

            public sealed class TagRule : ICliValidator<string>
            {
                public static ValueValidationOutcome Validate(string? value, ValidationContext context)
                    => value == "bad"
                        ? ValueValidationOutcome.Failure("tag.bad", message: "This tag is reserved.")
                        : ValueValidationOutcome.Success;
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type rootType = EmitAndLoad(generated.OutputCompilation)
            .GetType("ValidationParityFixture.Root", throwOnError: true)!;
        CommandModel generatedModel = (CommandModel)rootType.GetMethod("CreateModel")!
            .Invoke(null, [null, false])!;

        OptionDefinition count = new(
            "count",
            typeof(int),
            OptionArity.RequiredScalar,
            isRequired: true,
            validators: [CliValidators.Range(1, 10)]);
        OptionDefinition tags = new(
            "tags",
            typeof(IReadOnlyList<string>),
            OptionArity.GreedyCollection,
            elementType: typeof(string),
            validators:
            [
                CliValidators.Each<string>(CliValidators.StringLength(2, 5)),
                CliValidators.Each<string>(new ValueValidator<string>(static (value, _) =>
                    value == "bad"
                        ? ValueValidationOutcome.Failure("tag.bad", message: "This tag is reserved.")
                        : ValueValidationOutcome.Success))
            ]);
        OptionDefinition mode = new("mode", typeof(string), OptionArity.RequiredScalar, isRequired: true);
        CommandModel explicitModel = CommandModel.Create(
            new CommandBuilder("tool")
                .AddOption(count)
                .AddOption(tags)
                .AddOption(mode)
                .AddCrossValidator(context =>
                {
                    _ = context.TryGetOptionValue(count, out int countValue);
                    _ = context.TryGetOptionValue(mode, out string? modeValue);
                    return countValue > 5 && modeValue == "fast"
                        ? ValueValidationOutcome.Failure(
                            "cross.invalid",
                            mode,
                            message: "Fast mode requires a count of at most 5.")
                        : ValueValidationOutcome.Success;
                }));
        CliParser parser = new();

        ParseResult generatedRange = parser.Parse(generatedModel, ["--count=11", "--mode=slow"]);
        ParseResult explicitRange = parser.Parse(explicitModel, ["--count=11", "--mode=slow"]);
        ParseResult generatedItem = parser.Parse(generatedModel, ["--count=1", "--mode=slow", "--tags=good", "--tags=bad"]);
        ParseResult explicitItem = parser.Parse(explicitModel, ["--count=1", "--mode=slow", "--tags=good", "--tags=bad"]);
        ParseResult generatedCross = parser.Parse(generatedModel, ["--count=6", "--mode=fast"]);
        ParseResult explicitCross = parser.Parse(explicitModel, ["--count=6", "--mode=fast"]);
        ParseResult generatedValid = parser.Parse(
            generatedModel, ["--count=5", "--tags=good", "--mode=fast"]);
        ParseResult explicitValid = parser.Parse(
            explicitModel, ["--count=5", "--tags=good", "--mode=fast"]);

        Assert.AreEqual(ParseOutcome.Invalid, generatedRange.Outcome);
        Assert.AreEqual("range.invalid", generatedRange.Diagnostics.Single().FailureCode);
        Assert.AreEqual(ParseOutcome.Invalid, generatedItem.Outcome);
        Assert.AreEqual("tag.bad", generatedItem.Diagnostics.Single().FailureCode);
        Assert.AreEqual(ParseOutcome.Invalid, generatedCross.Outcome);
        Assert.AreEqual("cross.invalid", generatedCross.Diagnostics.Single().FailureCode);
        Assert.AreEqual(ParseOutcome.Validated, generatedValid.Outcome);
        AssertDiagnosticsMatch(generatedRange, explicitRange);
        AssertDiagnosticsMatch(generatedItem, explicitItem);
        AssertDiagnosticsMatch(generatedCross, explicitCross);
        AssertDiagnosticsMatch(generatedValid, explicitValid);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-16")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-16-001")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-16-004")]
    public async Task Generate_LowersEnvironmentMetadataForCommandsAndOptionPacks()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;

            namespace EnvironmentFixture;

            [CliCommand("environment-tool", IsRoot = true)]
            public partial class Root(Pack pack)
            {
                [CliOption(IsRequired = true, EnvironmentVariableName = "CUSTOM_NAME")]
                public required string Name { get; init; }

                [CliHandler]
                private int Run() => Name.Length + pack.Tenant.Length;
            }

            [CliOptionPack]
            public partial class Pack
            {
                [CliOption(IsRequired = true, EnvironmentVariableBinding = EnvironmentVariableBinding.Enabled)]
                public required string Tenant { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assert.IsNotEmpty(
            generated.RunResult.Results.SelectMany(static run => run.GeneratedSources),
            string.Join(Environment.NewLine, generated.RunResult.Results.Select(static run => run.Exception?.ToString())));
        Type rootType = EmitAndLoad(generated.OutputCompilation).GetType("EnvironmentFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        OptionDefinition name = model.Root.Options.Single(static option => option.Name == "--name");
        OptionDefinition tenant = model.Root.Options.Single(static option => option.Name == "--tenant");
        Assert.AreEqual("CUSTOM_NAME", name.EnvironmentVariableName);
        Assert.AreEqual(EnvironmentVariableBinding.Inherit, name.EnvironmentVariableBinding);
        Assert.AreEqual(EnvironmentVariableBinding.Enabled, tenant.EnvironmentVariableBinding);

        CliHostOptions options = new(
            enableEnvironmentVariables: true,
            environmentVariableLookup: static variable => variable switch
            {
                "CUSTOM_NAME" => "Mauve",
                "ENVIRONMENT_TOOL_TENANT" => "workspace",
                _ => null
            });
        InvocationResult result = await new CliInvoker().InvokeAsync(
            model, [], options, TestContext.CancellationToken).ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual(14, result.ExitCode);
        Assert.AreEqual(ValueOrigin.Environment, result.ParseResult!.Values.Single(value => ReferenceEquals(value.Option, name)).Origin);
        Assert.AreEqual(ValueOrigin.Environment, result.ParseResult.Values.Single(value => ReferenceEquals(value.Option, tenant)).Origin);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-002")]
    public void Generate_UpdatesParentOnlyHierarchyWhenAnEdgeChanges()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            namespace ParentFixture;
            [CliCommand("tool", IsRoot = true)] public partial class Root { }
            [CliCommand("first")] [CliParent<Root>] public partial class First { }
            [CliCommand("second")] [CliParent<Root>] public partial class Second { }
            [CliCommand("leaf")] [CliParent<First>] public partial class Leaf { }
            """;
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview);
        CSharpCompilation input = CreateCompilation(CSharpSyntaxTree.ParseText(
            declaration, parseOptions, cancellationToken: TestContext.CancellationToken));
        GeneratorDriver driver = CreateDriver(parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out Compilation initialOutput, out _, TestContext.CancellationToken);
        string[] initialSources = GetGeneratedSources(driver);
        Assert.IsEmpty(GetCompilerErrors(initialOutput));

        driver = driver.RunGenerators(input, TestContext.CancellationToken);
        Assert.AreSequenceEqual(initialSources, GetGeneratedSources(driver));

        string edited = declaration.Replace("CliParent<First>", "CliParent<Second>", StringComparison.Ordinal);
        CSharpCompilation editedInput = CreateCompilation(CSharpSyntaxTree.ParseText(
            edited, parseOptions, cancellationToken: TestContext.CancellationToken));
        driver = driver.RunGeneratorsAndUpdateCompilation(editedInput, out Compilation editedOutput, out ImmutableArray<Diagnostic> diagnostics, TestContext.CancellationToken);
        Assert.IsFalse(diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.IsEmpty(GetCompilerErrors(editedOutput));
        Type rootType = EmitAndLoad(editedOutput).GetType("ParentFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.IsEmpty(model.Root.Children[0].Children);
        Assert.AreEqual("leaf", model.Root.Children[1].Children[0].Name);
        Assert.AreNotEqual(string.Join("\n", initialSources), string.Join("\n", GetGeneratedSources(driver)));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-002")]
    public async Task Generate_CombinesParentAndChildEdgesInGlobalSourceOrder()
    {
        const string firstFile = """
            using Mauve.Cli.Declarations;
            namespace MixedFixture;

            [CliCommand("tool", IsRoot = true)]
            [CliChild<Second>]
            public partial class Root { }

            [CliCommand("first")]
            [CliParent<Root>]
            public partial class First { }
            """;
        const string secondFile = """
            using Mauve.Cli.Declarations;
            namespace MixedFixture;

            [CliCommand("third")]
            [CliParent<Root>]
            public partial class Unrelated { }
            """;
        const string thirdFile = """
            using Mauve.Cli.Declarations;
            namespace MixedFixture;

            [CliCommand("second")]
            public partial class Second { }

            [CliCommand("leaf")]
            [CliParent<Second>]
            public partial class Leaf
            {
                [CliArgument]
                public string Value { get; init; }
                [CliHandler]
                private int Run() => Value.Length;
            }
            """;
        GeneratorResult generated = Generate(firstFile, secondFile, thirdFile);
        AssertNoErrors(generated);
        Type rootType = EmitAndLoad(generated.OutputCompilation).GetType("MixedFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.AreSequenceEqual(["second", "first", "third"], model.Root.Children.Select(static child => child.Name));
        InvocationResult result = await new CliInvoker().InvokeAsync(
            model, ["second", "leaf", "hello"], TestContext.CancellationToken).ConfigureAwait(false);
        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual(5, result.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    public void Generate_RejectsUnionConversionWhenTargetingNet10()
    {
        const string source = """
            using Mauve.Cli.Declarations;
            namespace UnionFixture;
            public union Choice(int, string);
            [CliCommand(IsRoot = true)]
            public partial class Root
            {
                [CliOption(IsRequired = true)] public Choice Value { get; init; }
            }
            """;
        CSharpParseOptions parseOptions = new(
            LanguageVersion.Preview,
            DocumentationMode.Parse,
            preprocessorSymbols: ["NET10_0"]);
        SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText(
            source, parseOptions, cancellationToken: TestContext.CancellationToken);
        CSharpCompilation compilation = CreateCompilation(syntaxTree);
        GeneratorDriver driver = CreateDriver(parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(
            compilation,
            out Compilation output,
            out _,
            TestContext.CancellationToken);

        Assert.Contains(
            static diagnostic => diagnostic.Id == "CS1029"
                && diagnostic.GetMessage(CultureInfo.InvariantCulture)
                    .Contains("Union conversion requires targeting .NET 11 or later.", StringComparison.Ordinal),
            GetCompilerErrors(output));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_ReportsBothDeclarationsOfTheSameEdge()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)]
            [CliChild<Leaf>]
            public partial class Root { }
            [CliCommand]
            [CliParent<Root>]
            public partial class Leaf { }
            """;
        GeneratorResult generated = Generate(declaration);
        Diagnostic[] diagnostics = [.. generated.GeneratorDiagnostics.Where(static item => item.Id == "MCLI003")];
        Assert.HasCount(2, diagnostics);
        Assert.AreSequenceEqual(
            ["CliChild<Leaf>", "CliParent<Root>"],
            diagnostics.Select(diagnostic => diagnostic.Location.SourceTree!.GetText(TestContext.CancellationToken).ToString(diagnostic.Location.SourceSpan))
                .OrderBy(static text => text, StringComparer.Ordinal));
        Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
            generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_ConflictingEdgeDoesNotInvalidateAnUnrelatedRoot()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] [CliChild<Leaf>] public partial class BadRoot { }
            [CliCommand(IsRoot = true)] [CliChild<Leaf>] public partial class GoodRoot { }
            [CliCommand] [CliParent<BadRoot>] public partial class Leaf { }
            """;
        GeneratorResult generated = Generate(declaration);
        Assert.AreEqual(2, generated.GeneratorDiagnostics.Count(static diagnostic => diagnostic.Id == "MCLI003"));
        Assert.DoesNotContain(static source => source.HintName.Contains("BadRoot", StringComparison.Ordinal),
            generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        Assert.Contains(static source => source.HintName.Contains("GoodRoot", StringComparison.Ordinal),
            generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        Assert.IsEmpty(GetCompilerErrors(generated.OutputCompilation));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_RejectsCyclesAcrossAllDeclaredCommands()
    {
        string[] cycles =
        [
            "[CliParent<A>] public partial class A { }",
            "[CliParent<B>] public partial class A { } [CliCommand] [CliParent<A>] public partial class B { }",
            "[CliChild<B>] [CliParent<B>] public partial class A { } [CliCommand] public partial class B { }"
        ];
        foreach (string cycle in cycles)
        {
            string declaration = """
                using Mauve.Cli.Declarations;
                [CliCommand(IsRoot = true)] [CliChild<A>] public partial class Root { }
                [CliCommand]
                """ + cycle;
            GeneratorResult generated = Generate(declaration);
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic =>
                diagnostic.Id == "MCLI003" && diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains("cycle", StringComparison.Ordinal)));
            Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
                generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }

        const string disconnected = """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root { }
            [CliCommand] [CliParent<B>] public partial class A { }
            [CliCommand] [CliParent<A>] public partial class B { }
            """;
        GeneratorResult result = Generate(disconnected);
        Assert.IsTrue(result.GeneratorDiagnostics.Any(static diagnostic =>
            diagnostic.Id == "MCLI003" && diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains("cycle", StringComparison.Ordinal)));
        Assert.Contains(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
            result.RunResult.Results.SelectMany(static item => item.GeneratedSources));

        const string rootCycle = """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] [CliChild<A>] [CliParent<A>] public partial class Root { }
            [CliCommand] public partial class A { }
            """;
        GeneratorResult rootResult = Generate(rootCycle);
        Assert.IsTrue(rootResult.GeneratorDiagnostics.Any(static diagnostic =>
            diagnostic.Id == "MCLI003" && diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains("cycle", StringComparison.Ordinal)));
        Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
            rootResult.RunResult.Results.SelectMany(static item => item.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_RejectsInvalidParentTargetsAndRootChildren()
    {
        string[] declarations =
        [
            """
            [CliCommand(IsRoot = true)] [CliChild<Leaf>] public partial class Root { }
            [CliCommand] [CliParent<NotCommand>] public partial class Leaf { }
            public class NotCommand { }
            """,
            """
            [CliCommand(IsRoot = true)] [CliParent<Other>] public partial class Root { }
            [CliCommand] public partial class Other { }
            """
        ];
        foreach (string declaration in declarations)
        {
            GeneratorResult generated = Generate("using Mauve.Cli.Declarations;\n" + declaration);
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI003"));
            Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
                generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_InfersXmlMetadataAndShellExamplesWithExplicitModelParity()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace XmlFixture;

            /// <summary>Manage &amp; inspect tasks.</summary>
            /// <remarks>Root details.</remarks>
            [CliCommand("todo", IsRoot = true)]
            [CliChild<ItemCommand>]
            public partial class Root { }

            [CliCommand]
            [CliChild<AddCommand>]
            public partial class ItemCommand { }

            /// <summary>Add a task.</summary>
            /// <remarks>First paragraph.<para>More details.</para></remarks>
            /// <example><code>add --text "A  A"</code></example>
            /// <example><code language="shell">$0 item add --text AAA</code></example>
            /// <example><code language="csharp">
            /// var builder = new AddCommand();
            /// builder.ToString();
            /// </code></example>
            [CliCommand]
            public partial class AddCommand(NetworkPack network)
            {
                /// <summary>Task text.</summary>
                [CliOption(IsRequired = true)]
                public string Text { get; init; }

                /// <summary>Optional <see langword="string"/> label.</summary>
                [CliArgument(MinimumValues = 0)]
                public string? Label { get; init; }
            }

            /// <summary>Network</summary>
            /// <remarks>Network settings.</remarks>
            [CliOptionPack]
            public partial class NetworkPack
            {
                /// <summary>Endpoint address.</summary>
                [CliOption(IsRequired = true)]
                public string Endpoint { get; init; }
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        CommandModel model = (CommandModel)fixture.GetType("XmlFixture.Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        CommandDefinition add = model.Root.Children[0].Children[0];
        HelpDocument help = HelpDocument.Create(model, add, "runner");

        CommandBuilder explicitAdd = new("add")
        {
            Description = "Add a task.",
            LongDescription = "First paragraph.\nMore details."
        };
        _ = explicitAdd.AddOption(new OptionDefinition("--text", typeof(string), OptionArity.RequiredScalar,
            isRequired: true, description: "Task text."));
        _ = explicitAdd.AddPositional(new PositionalDefinition("label", typeof(string), minimumValues: 0,
            allowsNull: true, description: "Optional string label."));
        _ = explicitAdd.AddPack("network", new OptionPackBuilder()
            .AddOption(new OptionDefinition("--endpoint", typeof(string), OptionArity.RequiredScalar,
                isRequired: true, description: "Endpoint address.")), "Network", "Network settings.");
        _ = explicitAdd.AddExample("add --text \"A  A\"").AddExample("$0 item add --text AAA");
        CommandModel explicitModel = CommandModel.Create(new CommandBuilder("todo")
            .AddChild(new CommandBuilder("item").AddChild(explicitAdd)));

        Assert.AreEqual("Manage & inspect tasks.", model.Root.Description);
        Assert.AreEqual("Root details.", model.Root.LongDescription);
        Assert.AreEqual("Add a task.", add.Description);
        Assert.AreEqual("First paragraph.\nMore details.", add.LongDescription);
        Assert.AreEqual("Task text.", add.Options[0].Description);
        Assert.AreEqual("Optional string label.", add.Positionals[0].Description);
        Assert.AreEqual("Network", help.OptionGroups[1].Title);
        Assert.AreEqual("Network settings.", help.OptionGroups[1].Description);
        Assert.AreEqual(DocumentationNodeKind.Summary, model.Root.Documentation!.Sections[0].Kind);
        Assert.AreEqual(DocumentationNodeKind.Paragraph, add.Documentation!.Sections
            .Single(static section => section.Kind == DocumentationNodeKind.Remarks)
            .Children.Single(static node => node.Kind == DocumentationNodeKind.Paragraph).Kind);
        Assert.AreEqual(DocumentationNodeKind.Summary, add.Options[0].Documentation!.Sections[0].Kind);
        Assert.AreEqual(DocumentationNodeKind.Summary, help.OptionGroups[1].Documentation!.Sections[0].Kind);
        Assert.AreEqual(DocumentationNodeKind.Summary, help.Positionals[0].Documentation!.Sections[0].Kind);
        Assert.AreSequenceEqual(["todo item add --text \"A  A\"", "runner item add --text AAA"], [.. help.Examples]);
        Assert.AreEqual(
            HelpTextRenderer.Render(HelpDocument.Create(explicitModel, explicitModel.Root.Children[0].Children[0], "runner")),
            HelpTextRenderer.Render(help));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_ExpandsVerifiedAdditionalTextAndTracksUpdates()
    {
        string root = Path.Combine(Path.GetTempPath(), "mauve-include-fixture");
        const string declaration = """
            using Mauve.Cli.Declarations;
            /// <include file="docs.xml" path="/doc/member/*"/>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """;
        const string firstContent = "<doc><member><summary>First.</summary><remarks>Tracked.</remarks></member></doc>";
        const string secondContent = "<doc><member><summary>Second.</summary><remarks>Tracked.</remarks></member></doc>";
        string original = Path.Combine(root, "docs.xml");
        string snapshot = Path.Combine(root, "obj", "snapshot.xml");
        MemoryAdditionalText first = new(snapshot, firstContent);
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview, DocumentationMode.Parse);
        CSharpCompilation compilation = CreateCompilation(CSharpSyntaxTree.ParseText(
            declaration, parseOptions, path: Path.Combine(root, "Command.cs"), cancellationToken: TestContext.CancellationToken));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new CliModelGenerator().AsSourceGenerator()], [first], parseOptions,
            new IncludeOptionsProvider(root, original, snapshot, HashContent(firstContent)));
        driver = driver.RunGeneratorsAndUpdateCompilation(
            compilation, out Compilation output, out ImmutableArray<Diagnostic> diagnostics, TestContext.CancellationToken);
        AssertNoErrors(new GeneratorResult(driver.GetRunResult(), output, diagnostics));
        CommandModel firstModel = (CommandModel)EmitAndLoad(output).GetType("Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.AreEqual("First.", firstModel.Root.Description);
        Assert.AreEqual("Tracked.", firstModel.Root.LongDescription);

        MemoryAdditionalText second = new(snapshot, secondContent);
        driver = driver.ReplaceAdditionalText(first, second)
            .WithUpdatedAnalyzerConfigOptions(new IncludeOptionsProvider(root, original, snapshot, HashContent(secondContent)));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out output, out diagnostics, TestContext.CancellationToken);
        AssertNoErrors(new GeneratorResult(driver.GetRunResult(), output, diagnostics));
        CommandModel secondModel = (CommandModel)EmitAndLoad(output).GetType("Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.AreEqual("Second.", secondModel.Root.Description);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_ResolvesIncludesRelativeToEachPartialDeclaration()
    {
        string root = Path.Combine(Path.GetTempPath(), "mauve-include-partials");
        string first = "<doc><summary>First directory.</summary></doc>";
        string second = "<doc><remarks>Second directory.</remarks></doc>";
        string firstSnapshot = Path.Combine(root, "obj", "first.xml");
        string secondSnapshot = Path.Combine(root, "obj", "second.xml");
        CSharpParseOptions options = new(LanguageVersion.Preview, DocumentationMode.Parse);
        CSharpCompilation compilation = CreateCompilation(
            CSharpSyntaxTree.ParseText("""
                using Mauve.Cli.Declarations;
                /// <include file="docs.xml" path="/doc/summary"/>
                [CliCommand("tool", IsRoot = true)]
                public partial class Root { }
                """, options, path: Path.Combine(root, "one", "Root.cs"), cancellationToken: TestContext.CancellationToken),
            CSharpSyntaxTree.ParseText("""
                /// <include file="docs.xml" path="/doc/remarks"/>
                public partial class Root { }
                """, options, path: Path.Combine(root, "two", "Root.cs"), cancellationToken: TestContext.CancellationToken));
        AdditionalText[] files =
        [
            new MemoryAdditionalText(firstSnapshot, first),
            new MemoryAdditionalText(secondSnapshot, second)
        ];
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new CliModelGenerator().AsSourceGenerator()], files, options,
            new IncludeOptionsProvider(root,
                (Path.Combine(root, "one", "docs.xml"), firstSnapshot, HashContent(first)),
                (Path.Combine(root, "two", "docs.xml"), secondSnapshot, HashContent(second))));
        driver = driver.RunGeneratorsAndUpdateCompilation(
            compilation, out Compilation output, out ImmutableArray<Diagnostic> diagnostics, TestContext.CancellationToken);
        AssertNoErrors(new GeneratorResult(driver.GetRunResult(), output, diagnostics));
        CommandModel model = (CommandModel)EmitAndLoad(output).GetType("Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.AreEqual("First directory.", model.Root.Description);
        Assert.AreEqual("Second directory.", model.Root.LongDescription);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_ExpandsNestedIncludesAndRejectsCycles()
    {
        string root = Path.Combine(Path.GetTempPath(), "mauve-include-nested");
        string first = """<doc><include file="nested/second.xml" path="/doc/*"/></doc>""";
        string second = "<doc><summary>Nested documentation.</summary></doc>";
        string cycle = """<doc><include file="../first.xml" path="/doc/*"/></doc>""";
        string firstSnapshot = Path.Combine(root, "obj", "first.xml");
        string secondSnapshot = Path.Combine(root, "obj", "second.xml");
        CSharpParseOptions options = new(LanguageVersion.Preview, DocumentationMode.Parse);
        CSharpCompilation compilation = CreateCompilation(CSharpSyntaxTree.ParseText("""
            using Mauve.Cli.Declarations;
            /// <include file="first.xml" path="/doc/*"/>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """, options, path: Path.Combine(root, "Root.cs"), cancellationToken: TestContext.CancellationToken));

        foreach (string content in new[] { second, cycle })
        {
            AdditionalText[] files =
            [
                new MemoryAdditionalText(firstSnapshot, first),
                new MemoryAdditionalText(secondSnapshot, content)
            ];
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                [new CliModelGenerator().AsSourceGenerator()], files, options,
                new IncludeOptionsProvider(root,
                    (Path.Combine(root, "first.xml"), firstSnapshot, HashContent(first)),
                    (Path.Combine(root, "nested", "second.xml"), secondSnapshot, HashContent(content))));
            driver = driver.RunGeneratorsAndUpdateCompilation(
                compilation, out Compilation output, out ImmutableArray<Diagnostic> diagnostics, TestContext.CancellationToken);
            if (content == cycle)
            {
                Assert.Contains(static diagnostic => diagnostic.Id == "MCLI002", diagnostics);
                Assert.IsEmpty(driver.GetRunResult().Results.SelectMany(static result => result.GeneratedSources));
            }
            else
            {
                AssertNoErrors(new GeneratorResult(driver.GetRunResult(), output, diagnostics));
                CommandModel model = (CommandModel)EmitAndLoad(output).GetType("Root", throwOnError: true)!
                    .GetMethod("CreateModel")!.Invoke(null, [null, false])!;
                Assert.AreEqual("Nested documentation.", model.Root.Description);
            }
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_RejectsInvalidOrUnverifiedIncludes()
    {
        string root = Path.Combine(Path.GetTempPath(), "mauve-include-fixture");
        string original = Path.Combine(root, "docs.xml");
        string snapshot = Path.Combine(root, "obj", "snapshot.xml");
        string[] contents =
        [
            "<!DOCTYPE doc [<!ENTITY x SYSTEM 'file:///external'>]><doc><summary>&x;</summary></doc>",
            "<doc><summary>Unclosed.</doc>",
            "<doc><summary>Valid.</summary></doc>"
        ];
        string[] paths = ["/doc/*", "/doc/*", "/doc/missing"];
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview, DocumentationMode.Parse);
        for (int index = 0; index < contents.Length + 2; index++)
        {
            string content = index < contents.Length ? contents[index] : contents[2];
            string path = index < paths.Length ? paths[index] : "/doc/*";
            string file = index == contents.Length ? "../outside.xml" : "docs.xml";
            string hash = index == contents.Length + 1 ? "invalid" : HashContent(content);
            CSharpCompilation compilation = CreateCompilation(CSharpSyntaxTree.ParseText($$"""
                using Mauve.Cli.Declarations;
                /// <include file="{{file}}" path="{{path}}"/>
                [CliCommand("tool", IsRoot = true)]
                public partial class Root { }
                """, parseOptions, path: Path.Combine(root, "Command.cs"), cancellationToken: TestContext.CancellationToken));
            MemoryAdditionalText additional = new(snapshot, content);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                [new CliModelGenerator().AsSourceGenerator()], [additional], parseOptions,
                new IncludeOptionsProvider(root, original, snapshot, hash));
            driver = driver.RunGeneratorsAndUpdateCompilation(
                compilation, out _, out ImmutableArray<Diagnostic> diagnostics, TestContext.CancellationToken);
            Assert.Contains(static diagnostic => diagnostic.Id == "MCLI002", diagnostics);
            Assert.IsEmpty(driver.GetRunResult().Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public async Task Generate_DoesNotExpandExternalDocumentationIncludesOrExecuteExamples()
    {
        string includedSummary = $"ExternalIncludeSentinel-{Guid.NewGuid():N}";
        string includeFileName = "external-doc.xml";
        string externalXml = $"""
            <doc>
              <members>
                <member name="T:XmlIncludeSecurityFixture.Root">
                  <summary>{includedSummary}</summary>
                  <example><code language="shell">tool --external-example "must-not-appear"</code></example>
                </member>
              </members>
            </doc>
            """;
        TrackingXmlReferenceResolver resolver = new(externalXml);

        const string declarationTemplate = """
            using Mauve.Cli.Declarations;

            namespace XmlIncludeSecurityFixture;

            /// <include file="INCLUDE_SENTINEL" path="/doc/members/member[@name='T:XmlIncludeSecurityFixture.Root']/*" />
            /// <example><code language="shell">tool --sentinel "do-not-evaluate"</code></example>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root
            {
                [CliHandler]
                private int Run()
                {
                    ExecutionProbe.RecordHandlerCall();
                    return 0;
                }
            }

            public static class ExecutionProbe
            {
                public static int HandlerCalls { get; private set; }

                public static void RecordHandlerCall() => HandlerCalls++;
            }
            """;
        string declaration = declarationTemplate.Replace(
            "INCLUDE_SENTINEL", includeFileName, StringComparison.Ordinal);
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview, DocumentationMode.Parse);
        SyntaxTree tree = CSharpSyntaxTree.ParseText(
            declaration,
            parseOptions,
            path: "XmlIncludeSecurityFixture.cs",
            cancellationToken: TestContext.CancellationToken);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "GeneratorFixture",
            [tree],
            GetReferences(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                xmlReferenceResolver: resolver));
        GeneratorDriver driver = CreateDriver(parseOptions).RunGeneratorsAndUpdateCompilation(
            compilation,
            out Compilation output,
            out ImmutableArray<Diagnostic> diagnostics,
            TestContext.CancellationToken);
        GeneratorResult generated = new(driver.GetRunResult(), output, diagnostics);
        Assert.AreEqual(0, resolver.ResolveCount);
        Assert.AreEqual(0, resolver.OpenReadCount);
        Assert.IsTrue(generated.RunResult.Diagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
        Assert.DoesNotContain(
            static source => source.Contains("ExternalIncludeSentinel-", StringComparison.Ordinal)
                || source.Contains("must-not-appear", StringComparison.Ordinal),
            GetGeneratedSources(driver));

        SyntaxTree withoutInclude = CSharpSyntaxTree.ParseText(
            declaration.Replace(
                """/// <include file="external-doc.xml" path="/doc/members/member[@name='T:XmlIncludeSecurityFixture.Root']/*" />""",
                string.Empty, StringComparison.Ordinal),
            parseOptions, path: "XmlIncludeSecurityFixture.cs", cancellationToken: TestContext.CancellationToken);
        CSharpCompilation withoutIncludeCompilation = compilation.ReplaceSyntaxTree(tree, withoutInclude);
        driver = CreateDriver(parseOptions).RunGeneratorsAndUpdateCompilation(
            withoutIncludeCompilation, out output, out diagnostics, TestContext.CancellationToken);
        generated = new GeneratorResult(driver.GetRunResult(), output, diagnostics);
        AssertNoErrors(generated);

        Assembly fixture = EmitAndLoad(output);
        Type rootType = fixture.GetType("XmlIncludeSecurityFixture.Root", throwOnError: true)!;
        Type probeType = fixture.GetType("XmlIncludeSecurityFixture.ExecutionProbe", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!
            .Invoke(null, [null, false])!;
        HelpDocument help = HelpDocument.Create(model, model.Root, "tool");

        Assert.IsNull(model.Root.Description);
        Assert.AreSequenceEqual(["tool --sentinel \"do-not-evaluate\""], [.. help.Examples]);
        Assert.DoesNotContain(
            static source => source.Contains("ExternalIncludeSentinel-", StringComparison.Ordinal)
                || source.Contains("must-not-appear", StringComparison.Ordinal),
            GetGeneratedSources(driver));
        Assert.AreEqual(0, (int)probeType.GetProperty("HandlerCalls")!.GetValue(null)!);

        InvocationResult result = await new CliInvoker()
            .InvokeAsync(model, [], TestContext.CancellationToken)
            .ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual(1, (int)probeType.GetProperty("HandlerCalls")!.GetValue(null)!);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_RejectsExternalEntityDocumentationWithoutResolvingIt()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            /// <!DOCTYPE doc [<!ENTITY external SYSTEM "external.xml">]>
            /// <summary>&external;</summary>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """;
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview, DocumentationMode.Parse);
        SyntaxTree tree = CSharpSyntaxTree.ParseText(declaration, parseOptions, path: "ExternalEntityFixture.cs",
            cancellationToken: TestContext.CancellationToken);
        TrackingXmlReferenceResolver resolver = new("<summary>external-sentinel</summary>");
        CSharpCompilation compilation = CSharpCompilation.Create("ExternalEntityFixture", [tree], GetReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable, xmlReferenceResolver: resolver));
        GeneratorDriver driver = CreateDriver(parseOptions).RunGeneratorsAndUpdateCompilation(
            compilation, out _, out _, TestContext.CancellationToken);
        GeneratorDriverRunResult result = driver.GetRunResult();

        Assert.Contains(static diagnostic => diagnostic.Id == "MCLI002"
            && diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains("CLI documentation must be valid XML", StringComparison.Ordinal), result.Diagnostics);
        Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
            result.Results.SelectMany(static run => run.GeneratedSources));
        Assert.AreEqual(0, resolver.ResolveCount);
        Assert.AreEqual(0, resolver.OpenReadCount);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_PreservesExplicitXmlMetadataOverridesIncludingEmptyAndNull()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace XmlOverrides;

            /// <summary>Inferred command summary.</summary>
            /// <remarks>Inferred long description.</remarks>
            [CliCommand("tool", IsRoot = true, Description = "Attribute summary", LongDescription = "")]
            public partial class Root(Pack pack)
            {
                /// <summary>Inferred option.</summary>
                [CliOption(IsRequired = true, Description = "Attribute option")]
                public string First { get; init; }

                /// <summary>Inferred option.</summary>
                [CliOption(IsRequired = true, Description = "")]
                public string Second { get; init; }

                /// <summary>Inferred option.</summary>
                [CliOption(IsRequired = true, Description = null)]
                public string Third { get; init; }

                /// <summary>Inferred argument.</summary>
                [CliArgument(Description = "")]
                public string Argument { get; init; }
            }

            /// <summary>Inferred title.</summary>
            /// <remarks>Inferred pack description.</remarks>
            [CliOptionPack(Title = "Attribute title", Description = "")]
            public partial class Pack
            {
                /// <summary>Inferred pack option.</summary>
                [CliOption(Description = "")]
                public bool Flag { get; init; }
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        CommandModel model = (CommandModel)fixture.GetType("XmlOverrides.Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        HelpDocument help = HelpDocument.Create(model);

        Assert.AreEqual("Attribute summary", model.Root.Description);
        Assert.AreEqual(string.Empty, model.Root.LongDescription);
        Assert.AreEqual("Attribute option", model.Root.Options[0].Description);
        Assert.AreEqual(string.Empty, model.Root.Options[1].Description);
        Assert.IsNull(model.Root.Options[2].Description);
        Assert.AreEqual(string.Empty, model.Root.Positionals[0].Description);
        Assert.AreEqual("Attribute title", help.OptionGroups[1].Title);
        Assert.AreEqual(string.Empty, help.OptionGroups[1].Description);
        Assert.AreEqual(string.Empty, help.OptionGroups[1].Options[0].Description);

        GeneratorResult emptyTitle = Generate(declaration.Replace(
            "Title = \"Attribute title\"", "Title = \"\"", StringComparison.Ordinal));
        AssertNoErrors(emptyTitle);
        Assembly emptyTitleFixture = EmitAndLoad(emptyTitle.OutputCompilation);
        CommandModel emptyTitleModel = (CommandModel)emptyTitleFixture.GetType("XmlOverrides.Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.AreEqual(string.Empty, HelpDocument.Create(emptyTitleModel).OptionGroups[1].Title);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_ExposesHandlerDocumentationWithoutRenderingItsSections()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            using System.Threading;

            namespace XmlHandler;
            /// <summary>Command summary.</summary>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root
            {
                /// <summary>Handler summary.</summary>
                /// <param name="cancellationToken">Handler token.</param>
                /// <returns>Handler result.</returns>
                /// <example><code language="csharp">Run();</code></example>
                [CliHandler]
                private int Run(CancellationToken cancellationToken) => 0;
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        CommandModel model = (CommandModel)EmitAndLoad(generated.OutputCompilation)
            .GetType("XmlHandler.Root", throwOnError: true)!.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        HelpDocument help = HelpDocument.Create(model);

        Assert.AreEqual("Command summary.", model.Root.Description);
        Assert.AreEqual("Handler summary.", help.HandlerDocumentation!.GetText(DocumentationNodeKind.Summary));
        Assert.AreEqual("Handler token.", help.HandlerDocumentation.GetText(DocumentationNodeKind.Parameter));
        Assert.AreEqual("Handler result.", help.HandlerDocumentation.GetText(DocumentationNodeKind.Returns));
        Assert.IsEmpty(help.Examples);
        Assert.DoesNotContain("Handler result.", HelpTextRenderer.Render(help), StringComparison.Ordinal);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_ResolvesInheritedDocumentationAndPreservesLocalSections()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace XmlInheritance;

            /// <remarks>Base remarks.</remarks>
            /// <example><code>$0 first</code></example>
            /// <example><code>$0 second</code></example>
            public class Base { }

            /// <summary>Interface summary.</summary>
            /// <remarks>Interface remarks.</remarks>
            public interface ICommand
            {
                /// <summary>Interface option.</summary>
                string? Value { get; }
            }

            /// <summary>Local summary.</summary>
            /// <inheritdoc/>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root : Base, ICommand
            {
                /// <inheritdoc/>
                [CliOption]
                public string? Value { get; init; }
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        CommandModel model = (CommandModel)fixture.GetType("XmlInheritance.Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        Assert.AreEqual("Local summary.", model.Root.Description);
        Assert.AreEqual("Base remarks.", model.Root.LongDescription);
        Assert.AreEqual("Interface option.", model.Root.Options[0].Description);
        Assert.AreSequenceEqual(["$0 first", "$0 second"], [.. model.Root.Examples]);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_InheritsOverriddenHandlerAndKeepsLocalParameterDocumentation()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            using System.Threading;
            namespace XmlHandlerInheritance;
            public class Source
            {
                /// <summary>Inherited handler.</summary>
                /// <param name="token">Inherited parameter.</param>
                /// <returns>Inherited result.</returns>
                public virtual int Run(CancellationToken token) => 0;
            }
            [CliCommand("tool", IsRoot = true)]
            public partial class Root : Source
            {
                /// <inheritdoc/>
                /// <param name="token">Local parameter.</param>
                [CliHandler]
                public override int Run(CancellationToken token) => 0;
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        CommandModel model = (CommandModel)EmitAndLoad(generated.OutputCompilation)
            .GetType("XmlHandlerInheritance.Root", throwOnError: true)!.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        CliDocumentation docs = HelpDocument.Create(model).HandlerDocumentation!;

        Assert.AreEqual("Inherited handler.", docs.GetText(DocumentationNodeKind.Summary));
        Assert.AreEqual("Local parameter.", docs.GetText(DocumentationNodeKind.Parameter));
        Assert.AreEqual("Inherited result.", docs.GetText(DocumentationNodeKind.Returns));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_MergesDistinctInheritedReferences()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            namespace XmlInheritedReferences;
            /// <seealso href="https://example.com/a"/>
            /// <seealso href="https://example.com/a"/>
            /// <exception cref="System.InvalidOperationException">First.</exception>
            /// <exception cref="System.InvalidOperationException">Duplicate.</exception>
            public class Source { }
            /// <seealso href="https://example.com/b"/>
            public interface ISource { }
            /// <inheritdoc/>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root : Source, ISource { }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        CommandModel model = (CommandModel)EmitAndLoad(generated.OutputCompilation)
            .GetType("XmlInheritedReferences.Root", throwOnError: true)!.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        IReadOnlyList<DocumentationNode> sections = model.Root.Documentation!.Sections;

        Assert.AreSequenceEqual(
            ["https://example.com/a", "https://example.com/b"],
            sections.Where(static node => node.Kind == DocumentationNodeKind.SeeAlso).Select(static node => node.Link).ToArray());
        Assert.HasCount(1, sections.Where(static node => node.Kind == DocumentationNodeKind.Exception).ToArray());
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_ResolvesExplicitInheritedDocumentationWithPath()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace XmlInheritancePath;

            /// <summary>Source summary.</summary>
            /// <remarks>Source remarks.</remarks>
            public class Source { }

            /// <inheritdoc cref="Source" path="/summary"/>
            /// <summary>Prefix <inheritdoc cref="Source" path="/summary/node()"/></summary>
            /// <inheritdoc cref="Source" path="remarks"/>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        CommandModel model = (CommandModel)fixture.GetType("XmlInheritancePath.Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        Assert.AreEqual("Prefix Source summary.", model.Root.Description);
        Assert.AreEqual("Source remarks.", model.Root.LongDescription);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_RejectsUnresolvedOrCyclicInheritedDocumentation()
    {
        string[] sourceDeclarations =
        [
            "/// <inheritdoc cref=\"Missing\"/>\npublic class Source { }",
            "/// <inheritdoc cref=\"Other\"/>\npublic class Source { }\n"
                + "/// <inheritdoc cref=\"Source\"/>\npublic class Other { }",
            "/// <summary>Source.</summary>\npublic class Source { }",
            "/// <summary>Source.</summary>\npublic class Source { }"
        ];
        for (int index = 0; index < sourceDeclarations.Length; index++)
        {
            string path = index switch
            {
                2 => " path=\"/missing\"",
                3 => " path=\"/\"",
                _ => string.Empty
            };
            GeneratorResult generated = Generate($$"""
                using Mauve.Cli.Declarations;
                namespace XmlInvalidInheritance;
                {{sourceDeclarations[index]}}
                /// <inheritdoc cref="Source"{{path}}/>
                [CliCommand("tool", IsRoot = true)]
                public partial class Root { }
                """);
            Assert.Contains(static diagnostic => diagnostic.Id == "MCLI002", generated.GeneratorDiagnostics);
            Assert.IsEmpty(generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_RejectsExcessiveDocumentationWithoutProducingARoot()
    {
        string[] contents =
        [
            string.Concat(string.Concat(Enumerable.Repeat("<b>", 70)), "deep",
                string.Concat(Enumerable.Repeat("</b>", 70))),
            new string('x', (1024 * 1024) + 1)
        ];
        foreach (string content in contents)
        {
            GeneratorResult generated = Generate($$"""
                using Mauve.Cli.Declarations;
                /// <summary>{{content}}</summary>
                [CliCommand("tool", IsRoot = true)]
                public partial class Root { }
                """);
            Assert.Contains(static diagnostic => diagnostic.Id == "MCLI002", generated.GeneratorDiagnostics);
            Assert.IsEmpty(generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_ExtractsXmlListsAsSeparateItems()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace XmlLists;

            /// <summary>Tasks.</summary>
            /// <remarks>Options:
            /// <list type="bullet">
            /// <item><description>First item</description></item>
            /// <item>
            /// <term>Second</term>
            /// <description>Details</description>
            /// </item>
            /// </list>
            /// Steps:
            /// <list type="number"><item><description>Prepare</description></item><item><description>Run</description></item></list>
            /// <list type="table"><listheader><term>Key</term><description>Meaning</description></listheader><item><term>Fast</term><description>Quick</description></item></list>
            /// </remarks>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        CommandModel model = (CommandModel)fixture.GetType("XmlLists.Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        Assert.AreEqual(
            "Options:\n- First item\n- Second: Details\nSteps:\n1. Prepare\n2. Run\n\nKey: Meaning\nFast: Quick",
            model.Root.LongDescription);
        string rendered = HelpTextRenderer.Render(HelpDocument.Create(model));
        Assert.Contains("  - First item\n  - Second: Details\n", rendered, StringComparison.Ordinal);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_PreservesNestedListsAndCodeInStructuredHelp()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            namespace XmlStructuredLayout;
            /// <summary>Show layout.</summary>
            /// <remarks>Try:
            /// <list type="bullet"><item><description>Outer
            /// <list type="number"><item><description>Inner item</description></item></list>
            /// </description></item></list>
            /// <code language="csharp">
            ///   if (ready)
            ///     Run("two  spaces");
            /// </code>
            /// Done.</remarks>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        CommandModel model = (CommandModel)EmitAndLoad(generated.OutputCompilation)
            .GetType("XmlStructuredLayout.Root", throwOnError: true)!.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        CommandDefinition root = model.Root;

        Assert.Contains("- Outer\n  1. Inner item", root.LongDescription!, StringComparison.Ordinal);
        Assert.Contains("    if (ready)\n      Run(\"two  spaces\");", root.LongDescription!, StringComparison.Ordinal);
        HelpDocument help = HelpDocument.Create(model);
        string rendered = HelpTextRenderer.Render(help, 30);
        Assert.Contains("    1. Inner item", rendered, StringComparison.Ordinal);
        Assert.Contains("      if (ready)\n        Run(\"two  spaces\");", rendered, StringComparison.Ordinal);
        Assert.IsTrue(rendered.Split('\n').All(static line => line.Length <= 30));

        CommandBuilder manual = new("tool")
        {
            Description = root.Description,
            LongDescription = root.LongDescription,
            Documentation = root.Documentation
        };
        Assert.AreEqual(rendered, HelpTextRenderer.Render(HelpDocument.Create(CommandModel.Create(manual)), 30));
        manual.LongDescription = "Explicit override.";
        string overridden = HelpTextRenderer.Render(HelpDocument.Create(CommandModel.Create(manual)), 30);
        Assert.Contains("Explicit override.", overridden, StringComparison.Ordinal);
        Assert.DoesNotContain("if (ready)", overridden, StringComparison.Ordinal);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_PreservesMemberSectionsAndInlineReferenceMetadata()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            namespace XmlStructuredSections;
            /// <summary><see langword="null"/> <see cref="System.String"/> <custom>custom text</custom></summary>
            /// <remarks><b>bold</b> <i>italic</i> <u>underlined</u> <tt>mono</tt></remarks>
            /// <seealso href="https://example.com/guide"/>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root
            {
                /// <summary>Handles <paramref name="token"/>.</summary>
                /// <param name="token">Cancellation token.</param>
                /// <returns>Exit code.</returns>
                /// <exception cref="System.InvalidOperationException">Failure.</exception>
                [CliHandler]
                private int Run(System.Threading.CancellationToken token) => 0;
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        CommandModel model = (CommandModel)EmitAndLoad(generated.OutputCompilation)
            .GetType("XmlStructuredSections.Root", throwOnError: true)!.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        HelpDocument help = HelpDocument.Create(model);

        Assert.AreEqual("null System.String custom text", help.Description);
        Assert.AreEqual("bold italic underlined mono", help.LongDescription);
        DocumentationNode related = help.Documentation!.Sections.Single(static node => node.Kind == DocumentationNodeKind.SeeAlso);
        Assert.AreEqual("https://example.com/guide", related.Link);
        CliDocumentation handler = help.HandlerDocumentation!;
        Assert.AreEqual("Handles token.", handler.GetText(DocumentationNodeKind.Summary));
        Assert.AreEqual("token", handler.Sections.Single(static node => node.Kind == DocumentationNodeKind.Parameter).Name);
        Assert.AreEqual("T:System.InvalidOperationException",
            handler.Sections.Single(static node => node.Kind == DocumentationNodeKind.Exception).Reference);
        Assert.DoesNotContain("Failure.", HelpTextRenderer.Render(help), StringComparison.Ordinal);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_HandlesEmptyNestedListEntries()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            /// <summary><list type="bullet"><item><description>Parent
            /// <list type="table"><item/><item/><item><description>Visible</description></item></list>
            /// </description></item></list></summary>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        CommandModel model = (CommandModel)EmitAndLoad(generated.OutputCompilation)
            .GetType("Root", throwOnError: true)!.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.Contains("Visible", HelpTextRenderer.Render(HelpDocument.Create(model)), StringComparison.Ordinal);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_ExtractsXmlLineBreaksAndLinkText()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace XmlLinks;

            /// <summary>First<br/>Second <see href="https://example.com"/>.</summary>
            /// <remarks>Read <a href="https://example.com">the guide</a><br/>then <see href="x:y"/>.</remarks>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        CommandModel model = (CommandModel)fixture.GetType("XmlLinks.Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        Assert.AreEqual("First\nSecond https://example.com.", model.Root.Description);
        Assert.AreEqual("Read the guide\nthen x:y.", model.Root.LongDescription);
        string rendered = HelpTextRenderer.Render(HelpDocument.Create(model));
        Assert.Contains("  First\n  Second https://example.com.", rendered, StringComparison.Ordinal);
        Assert.Contains("  Read the guide\n  then x:y.", rendered, StringComparison.Ordinal);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_UsesXmlValueForPropertiesOnlyWhenSummaryAndAttributeAreAbsent()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace XmlValues;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Pack pack)
            {
                /// <value>Option value.</value>
                [CliOption]
                public bool Flag { get; init; }

                /// <value>Argument value.</value>
                [CliArgument]
                public string Argument { get; init; }

                /// <summary>Summary wins.</summary>
                /// <value>Ignored value.</value>
                [CliOption]
                public bool Summary { get; init; }

                /// <value>Ignored value.</value>
                [CliOption(Description = null)]
                public bool Override { get; init; }

                /// <summary></summary>
                /// <value>Ignored value.</value>
                [CliOption]
                public bool Empty { get; init; }
            }

            [CliOptionPack]
            public partial class Pack
            {
                /// <value>Pack option value.</value>
                [CliOption]
                public bool Packed { get; init; }
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        CommandModel model = (CommandModel)fixture.GetType("XmlValues.Root", throwOnError: true)!
            .GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        Assert.AreEqual("Option value.", model.Root.Options.Single(static option => option.Name == "--flag").Description);
        Assert.AreEqual("Argument value.", model.Root.Positionals[0].Description);
        Assert.AreEqual("Summary wins.", model.Root.Options.Single(static option => option.Name == "--summary").Description);
        Assert.IsNull(model.Root.Options.Single(static option => option.Name == "--override").Description);
        Assert.AreEqual(string.Empty, model.Root.Options.Single(static option => option.Name == "--empty").Description);
        Assert.AreEqual("Pack option value.", model.Root.Options.Single(static option => option.Name == "--packed").Description);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_RejectsInvalidShellExamplesButIgnoresOtherLanguages()
    {
        string[] examples =
        [
            "<code> </code>",
            "<code language=\"shell\">one\n/// two</code>",
            "<code language=\"shell\"><c>add</c></code>",
            "<code>add &undefined;</code>",
            "<code>add</broken>"
        ];
        foreach (string example in examples)
        {
            GeneratorResult generated = Generate($$"""
                using Mauve.Cli.Declarations;
                /// <example>{{example}}</example>
                [CliCommand("tool", IsRoot = true)]
                public partial class Root { }
                """);
            Assert.Contains(static diagnostic => diagnostic.Id == "MCLI002", generated.GeneratorDiagnostics);
            Assert.IsEmpty(generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }

        GeneratorResult nonShell = Generate("""
            using Mauve.Cli.Declarations;
            /// <example><code language="csharp">
            /// int value = 1;
            /// value++;
            /// </code></example>
            /// <example><code language="other"></code></example>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """);
        AssertNoErrors(nonShell);
        Assert.DoesNotContain(static source => source.Contains("command.AddExample", StringComparison.Ordinal),
            nonShell.RunResult.Results.SelectMany(static result => result.GeneratedSources)
                .Select(static source => source.SourceText.ToString()));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-002")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-006")]
    public void Generate_UpdatesXmlOnlyEditsWithStableUnchangedOutput()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            /// <summary>Initial description.</summary>
            /// <example><code>$0 --help</code></example>
            [CliCommand("tool", IsRoot = true)]
            public partial class Root { }
            """;
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview, DocumentationMode.Parse);
        CSharpCompilation compilation = CreateCompilation(CSharpSyntaxTree.ParseText(
            declaration, parseOptions, cancellationToken: TestContext.CancellationToken));
        GeneratorDriver driver = CreateDriver(parseOptions).RunGenerators(compilation, TestContext.CancellationToken);
        string[] initial = GetGeneratedSources(driver);
        driver = driver.RunGenerators(compilation, TestContext.CancellationToken);
        Assert.AreSequenceEqual(initial, GetGeneratedSources(driver));
        CSharpCompilation edited = CreateCompilation(CSharpSyntaxTree.ParseText(
            declaration.Replace("Initial description.", "Updated description.", StringComparison.Ordinal)
                .Replace("$0 --help", "$0 --version", StringComparison.Ordinal), parseOptions,
            cancellationToken: TestContext.CancellationToken));
        driver = driver.RunGenerators(edited, TestContext.CancellationToken);
        Assert.Contains(static source => source.Contains("Updated description.", StringComparison.Ordinal)
            && source.Contains("$0 --version", StringComparison.Ordinal), GetGeneratedSources(driver));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-15")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-15-008")]
    public async Task Generate_RegistersCompletionProvidersFromGeneratedModel()
    {
        const string declaration = """
            using System.Collections.Generic;
            using System.IO;
            using System.Threading.Tasks;
            using Mauve.Cli.Completion;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;
            using Mauve.Cli.Invocation;

            namespace CompletionFixture;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root
            {
                [CliOption(IsRequired = true)]
                public string Name { get; init; }
            }

            public static class Fixture
            {
                public static async Task<string> Run()
                {
                    OptionDefinition option = Root.CreateModel().Root.Options[0];
                    CompletionProviderRegistry providers = new CompletionProviderRegistryBuilder()
                        .Register(option, static (_, _) => Values())
                        .Build();
                    using StringWriter output = new();
                    using StringWriter errors = new();
                    int code = await CliInvoker.RunAsync<Root>(
                        ["[completion:query-v1]", "--", "bash", "tool --name=a", "tool --name=a"],
                        [PredefinedDirectives.CreateCompletion("tool", providers: providers)],
                        new CliHostOptions(output, errors));
                    return $"{code}:{output}:{errors}";
                }

                private static async IAsyncEnumerable<CompletionValue> Values()
                {
                    yield return new CompletionValue("alpha");
                    await Task.CompletedTask;
                }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type type = fixture.GetType("CompletionFixture.Fixture", throwOnError: true)!;
        Task<string> task = (Task<string>)type.GetMethod("Run")!.Invoke(null, null)!;
        string output = await task.ConfigureAwait(false);

        Assert.AreEqual($"0:xYWxwaGE={Environment.NewLine}:", output);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-003")]
    public async Task Generate_CompilesAndRunsNestedAliasBinding()
    {
        GeneratorResult generated = Generate(_validDeclaration);
        AssertNoErrors(generated);

        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("GeneratorFixture.Root", throwOnError: true)!;
        CommandModel generatedModel = (CommandModel)rootType.GetMethod("CreateModel")!
            .Invoke(null, [null, false])!;
        InvocationResult generatedResult = await new CliInvoker()
            .InvokeAsync(generatedModel, ["c", "--count=3", "file.txt"], TestContext.CancellationToken)
            .ConfigureAwait(false);

        OptionDefinition count = new("--count", typeof(int), OptionArity.RequiredScalar, isRequired: true);
        PositionalDefinition file = new("file", typeof(string));
        CommandModel explicitModel = CommandModel.Create(
            new CommandBuilder("tool").AddChild(
                new CommandBuilder("copy")
                    .AddAlias("c")
                    .AddOption(count)
                    .AddPositional(file)
                    .SetHandler((context, _) =>
                    {
                        Assert.IsTrue(context.TryGetOptionValue(count, out int value));
                        Assert.IsTrue(context.TryGetPositionalValue(file, out string? path));
                        return value + path!.Length;
                    })));
        InvocationResult explicitResult = await new CliInvoker()
            .InvokeAsync(explicitModel, ["c", "--count=3", "file.txt"], TestContext.CancellationToken)
            .ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, generatedResult.Outcome);
        Assert.AreEqual(explicitResult.Outcome, generatedResult.Outcome);
        Assert.AreEqual(explicitResult.ExitCode, generatedResult.ExitCode);
        Assert.AreEqual("tool copy", string.Join(" ", generatedResult.ParseResult!.SelectedCommand!.Path));
        Assert.AreEqual(11, generatedResult.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    public async Task Generate_InjectsTypedAndKeyedServicesIntoConstructorsAndHandlers()
    {
        const string declaration = """
            using System;
            using System.IO;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Invocation;
            using Microsoft.Extensions.DependencyInjection;

            namespace InjectionFixture;

            public sealed class GreetingService
            {
                public GreetingService(string prefix) => Prefix = prefix;
                public string Prefix { get; }
                public string Create(string name) => Prefix + name + ".";
            }

            [CliCommand("tool", IsRoot = true)]
            public partial class Root([FromKeyedServices("constructor")] GreetingService greeting)
            {
                [CliOption]
                public string Name { get; init; } = "Ada";

                [CliHandler]
                private int Run(
                    [FromKeyedServices("stdout")] TextWriter output,
                    [FromKeyedServices("handler")] GreetingService handlerGreeting,
                    [FromService] GreetingService unkeyed)
                {
                    if (handlerGreeting.Prefix != "handler" || unkeyed.Prefix != "unkeyed")
                    {
                        throw new InvalidOperationException("The wrong service was injected.");
                    }

                    output.WriteLine(greeting.Create(Name));
                    return 0;
                }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("InjectionFixture.Root", throwOnError: true)!;
        Type greetingType = fixture.GetType("InjectionFixture.GreetingService", throwOnError: true)!;
        object constructorGreeting = Activator.CreateInstance(greetingType, ["Hello, "])!;
        object handlerGreeting = Activator.CreateInstance(greetingType, ["handler"])!;
        object unkeyedGreeting = Activator.CreateInstance(greetingType, ["unkeyed"])!;
        using ServiceProvider provider =
            new ServiceCollection()
                .AddSingleton(greetingType, unkeyedGreeting)
                .AddKeyedSingleton(greetingType, "constructor", constructorGreeting)
                .AddKeyedSingleton(greetingType, "handler", handlerGreeting)
                .BuildServiceProvider();
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, true])!;
        using StringWriter output = new();
        CliHostOptions options = CliHostOptions.CreateWithServices(
            services: provider, standardOutput: output, standardError: output);

        InvocationResult result = await new CliInvoker()
            .InvokeAsync(model, [], options, TestContext.CancellationToken)
            .ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual("Hello, Ada." + Environment.NewLine, output.ToString());
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-09")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-09-009")]
    public async Task Generate_PreservesBuiltInHandlerParametersAndStaticDynamicDispatch()
    {
        const string declaration = """
            using System.Threading;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Invocation;

            namespace HandlerBindingFixture;

            [CliCommand("tool", IsRoot = true)]
            [CliChild<OptionalTokenCommand>]
            [CliChild<NullableContextCommand>]
            [CliChild<DynamicCommand>]
            public partial class Root { }

            [CliCommand("token")]
            public partial class OptionalTokenCommand
            {
                [CliHandler]
                private int Run(CancellationToken cancellationToken = default) => 1;
            }

            [CliCommand("context")]
            public partial class NullableContextCommand
            {
                [CliHandler]
                private int Run(CommandInvocationContext? context) => context is not null ? 1 : -1;
            }

            [CliCommand("dynamic")]
            public partial class DynamicCommand
            {
                [CliHandler]
                private int Run([FromService] dynamic value) => 1;

                private int Run(string value) => 2;
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("HandlerBindingFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton<object>("service")
            .BuildServiceProvider();
        CliHostOptions options = CliHostOptions.CreateWithServices(provider);
        CliInvoker invoker = new();

        InvocationResult optionalToken = await invoker.InvokeAsync(
            model, ["token"], options, TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult nullableContext = await invoker.InvokeAsync(
            model, ["context"], options, TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult dynamicService = await invoker.InvokeAsync(
            model, ["dynamic"], options, TestContext.CancellationToken).ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, optionalToken.Outcome);
        Assert.AreEqual(1, optionalToken.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, nullableContext.Outcome);
        Assert.AreEqual(1, nullableContext.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, dynamicService.Outcome);
        Assert.AreEqual(1, dynamicService.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-09")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-09-009")]
    public async Task Generate_InjectsExplicitPackServiceSeparatelyFromIncludedOptionsPack()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace SamePackServiceFixture;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Pack options, [FromService] Pack hostPack)
            {
                [CliHandler]
                private int Run() => options.Value == "parsed" && hostPack.Value == "host" ? 1 : -1;
            }

            [CliOptionPack]
            public partial class Pack
            {
                [CliOption]
                public string Value { get; init; } = "default";
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("SamePackServiceFixture.Root", throwOnError: true)!;
        Type packType = fixture.GetType("SamePackServiceFixture.Pack", throwOnError: true)!;
        object hostPack = Activator.CreateInstance(packType)!;
        packType.GetProperty("Value")!.SetValue(hostPack, "host");
        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton(packType, hostPack)
            .BuildServiceProvider();
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        InvocationResult result = await new CliInvoker().InvokeAsync(
            model, ["--value=parsed"], CliHostOptions.CreateWithServices(provider), TestContext.CancellationToken)
            .ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual(1, result.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-09")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-09-009")]
    public void Generate_RejectsUnsupportedServiceParameterTypes()
    {
        string[] declarations =
        [
            """
            using Mauve.Cli.Declarations;
            namespace RefLikeConstructorFixture;
            [CliCommand(IsRoot = true)]
            public partial class Root([FromService] System.Span<byte> value) { }
            """,
            """
            using Mauve.Cli.Declarations;
            namespace RefLikeInferredConstructorFixture;
            [CliCommand(IsRoot = true)]
            public partial class Root(System.Span<byte> value) { }
            """,
            """
            using Mauve.Cli.Declarations;
            namespace RefLikeKeyedConstructorFixture;
            [CliCommand(IsRoot = true)]
            public partial class Root([FromKeyedServices("buffer")] System.Span<byte> value) { }
            """,
            """
            using Mauve.Cli.Declarations;
            namespace RefLikeHandlerFixture;
            [CliCommand(IsRoot = true)]
            public partial class Root
            {
                [CliHandler]
                private int Run([FromService] System.Span<byte> value) => value.Length;
            }
            """,
            """
            using Mauve.Cli.Declarations;
            namespace PointerConstructorFixture;
            [CliCommand(IsRoot = true)]
            public unsafe partial class Root([FromService] int* value) { }
            """,
            """
            using Mauve.Cli.Declarations;
            using Microsoft.Extensions.DependencyInjection;
            namespace FunctionPointerKeyedConstructorFixture;
            [CliCommand(IsRoot = true)]
            public unsafe partial class Root([FromKeyedServices("callback")] delegate*<void> value) { }
            """,
            """
            using Mauve.Cli.Declarations;
            namespace PointerHandlerFixture;
            [CliCommand(IsRoot = true)]
            public unsafe partial class Root
            {
                [CliHandler]
                private int Run(int* value) => 0;
            }
            """,
            """
            using Mauve.Cli.Declarations;
            namespace FunctionPointerHandlerFixture;
            [CliCommand(IsRoot = true)]
            public unsafe partial class Root
            {
                [CliHandler]
                private int Run(delegate*<void> callback) => 0;
            }
            """,
            """
            using Mauve.Cli.Declarations;
            using Microsoft.Extensions.DependencyInjection;
            namespace EmptyKeyConstructorFixture;
            [CliCommand(IsRoot = true)]
            public partial class Root([FromKeyedServices("")] string value) { }
            """,
            """
            using Mauve.Cli.Declarations;
            using Microsoft.Extensions.DependencyInjection;
            namespace WhitespaceKeyHandlerFixture;
            [CliCommand(IsRoot = true)]
            public partial class Root
            {
                [CliHandler]
                private int Run([FromKeyedServices("  ")] string value) => 0;
            }
            """
        ];

        foreach (string declaration in declarations)
        {
            GeneratorResult generated = Generate(declaration);
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
            Diagnostic[] invalidTypeArguments = [.. generated.OutputCompilation.GetDiagnostics(TestContext.CancellationToken)
                .Where(static diagnostic => diagnostic.Id == "CS0306")];
            Assert.IsEmpty(invalidTypeArguments, string.Join(Environment.NewLine, invalidTypeArguments));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    public async Task Generate_CompilesAndAwaitsAllSupportedAsyncHandlerShapes()
    {
        const string declaration = """
            using System.Threading;
            using System.Threading.Tasks;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Invocation;

            namespace AsyncHandlerFixture;

            [CliCommand("tool", IsRoot = true)]
            [CliChild<TaskCommand>]
            [CliChild<TaskWithCodeCommand>]
            [CliChild<ValueTaskCommand>]
            [CliChild<ValueTaskWithCodeCommand>]
            public partial class Root
            {
            }

            [CliCommand]
            public partial class TaskCommand
            {
                [CliHandler]
                private async Task Run()
                {
                    await Task.Yield();
                }
            }

            [CliCommand]
            public partial class TaskWithCodeCommand
            {
                [CliHandler]
                private async Task<int> Run(CancellationToken cancellationToken)
                {
                    await Task.Yield();
                    return cancellationToken.CanBeCanceled ? 17 : -1;
                }
            }

            [CliCommand]
            public partial class ValueTaskCommand
            {
                [CliHandler]
                private async ValueTask Run(CommandInvocationContext context)
                {
                    await Task.Yield();
                    if (context.Command.Name != "value-task")
                    {
                        throw new System.InvalidOperationException("The generated invocation context is incorrect.");
                    }
                }
            }

            [CliCommand]
            public partial class ValueTaskWithCodeCommand
            {
                [CliHandler]
                private async ValueTask<int> Run()
                {
                    await Task.Yield();
                    return 23;
                }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);

        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("AsyncHandlerFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        using CancellationTokenSource handlerCancellation = new();
        InvocationResult task = await new CliInvoker()
            .InvokeAsync(model, ["task"], TestContext.CancellationToken)
            .ConfigureAwait(false);
        InvocationResult taskWithCode = await new CliInvoker()
            .InvokeAsync(model, ["task-with-code"], handlerCancellation.Token)
            .ConfigureAwait(false);
        InvocationResult valueTask = await new CliInvoker()
            .InvokeAsync(model, ["value-task"], TestContext.CancellationToken)
            .ConfigureAwait(false);
        InvocationResult valueTaskWithCode = await new CliInvoker()
            .InvokeAsync(model, ["value-task-with-code"], TestContext.CancellationToken)
            .ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, task.Outcome);
        Assert.AreEqual(0, task.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, taskWithCode.Outcome);
        Assert.AreEqual(17, taskWithCode.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, valueTask.Outcome);
        Assert.AreEqual(0, valueTask.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, valueTaskWithCode.Outcome);
        Assert.AreEqual(23, valueTaskWithCode.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    public async Task Generate_ForwardCancellationTokenToAsyncHandler()
    {
        const string declaration = """
            using System.Threading;
            using System.Threading.Tasks;
            using Mauve.Cli.Declarations;

            namespace AsyncCancellationFixture;

            [CliCommand("wait", IsRoot = true)]
            public partial class WaitCommand
            {
                [CliHandler]
                private async Task<int> Run(CancellationToken cancellationToken)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return 1;
                }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);

        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("AsyncCancellationFixture.WaitCommand", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        using CancellationTokenSource cancellationSource = new();
        Task<InvocationResult> running = new CliInvoker()
            .InvokeAsync(model, [], cancellationSource.Token)
            .AsTask();

        await cancellationSource.CancelAsync().ConfigureAwait(false);
        InvocationResult result = await running
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken)
            .ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Cancelled, result.Outcome);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-005")]
    public async Task Generate_ConstrainsSynchronousEntrypointToSynchronousCommandTrees()
    {
        const string syncDeclaration = """
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Invocation;
            using System.Threading.Tasks;

            namespace InvocationCapabilityFixture;

            [CliCommand("sync", IsRoot = true)]
            public partial class SyncRoot
            {
                [CliHandler]
                private int Run() => 3;
            }

            [CliCommand("empty", IsRoot = true)]
            public partial class EmptyRoot
            {
            }

            public static class SyncEntrypoints
            {
                public static int RunSync() => CliInvoker.Run<SyncRoot>([]);
                public static Task<int> RunAsync() => CliInvoker.RunAsync<SyncRoot>([]);
                public static int RunHandlerless() => CliInvoker.Run<EmptyRoot>([]);
                public static Task<int> RunWithDirectives() => CliInvoker.RunAsync<SyncRoot>(
                    [], [PredefinedDirectives.CreateDebug(), PredefinedDirectives.CreateCompletion("sync")]);
            }
            """;
        const string asyncDeclaration = """
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Invocation;
            using System.Threading.Tasks;

            namespace InvocationCapabilityFixture;

            [CliCommand("async", IsRoot = true)]
            [CliChild<AsyncChild>]
            public partial class AsyncRoot
            {
            }

            [CliCommand("child")]
            public partial class AsyncChild
            {
                [CliHandler]
                private async Task<int> Run()
                {
                    await Task.Yield();
                    AsyncState.Completed = true;
                    return 17;
                }
            }

            public static class AsyncState
            {
                public static bool Completed { get; set; }
            }

            public static class AsyncEntrypoints
            {
                public static Task<int> RunAsync() => CliInvoker.RunAsync<AsyncRoot>(["child"]);
                public static bool HandlerCompleted => AsyncState.Completed;
            }
            """;

        GeneratorResult sync = Generate(syncDeclaration);
        GeneratorResult async = Generate(asyncDeclaration);
        AssertNoErrors(sync);
        AssertNoErrors(async);
        Assert.IsEmpty(GetCompilerErrors(sync.OutputCompilation));
        Assert.IsEmpty(GetCompilerErrors(async.OutputCompilation));

        Type syncEntrypoints = EmitAndLoad(sync.OutputCompilation)
            .GetType("InvocationCapabilityFixture.SyncEntrypoints", throwOnError: true)!;
        Assert.AreEqual(3, (int)syncEntrypoints.GetMethod("RunSync")!.Invoke(null, null)!);
        Assert.AreEqual(3, await ((Task<int>)syncEntrypoints.GetMethod("RunAsync")!.Invoke(null, null)!)
            .ConfigureAwait(false));
        Assert.AreEqual(1, (int)syncEntrypoints.GetMethod("RunHandlerless")!.Invoke(null, null)!);

        Type asyncEntrypoints = EmitAndLoad(async.OutputCompilation)
            .GetType("InvocationCapabilityFixture.AsyncEntrypoints", throwOnError: true)!;
        Assert.AreEqual(17, await ((Task<int>)asyncEntrypoints.GetMethod("RunAsync")!.Invoke(null, null)!)
            .ConfigureAwait(false));
        Assert.IsTrue((bool)asyncEntrypoints.GetProperty("HandlerCompleted")!.GetValue(null)!);

        Compilation rejectedSyncCall = AddSource(
            async.OutputCompilation,
            "namespace InvocationCapabilityFixture; public static class InvalidEntrypoint { public static int Run() => Mauve.Cli.Invocation.CliInvoker.Run<AsyncRoot>([]); }");

        Assert.Contains(
            static diagnostic => diagnostic.Id == "CS0311",
            GetCompilerErrors(rejectedSyncCall));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_RejectsAsyncVoidAndUnsupportedAsyncResultTypes()
    {
        const string asyncVoidDeclaration = """
            using System.Threading.Tasks;
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class AsyncVoidCommand
            {
                [CliHandler]
                private async void Run()
                {
                    await Task.Yield();
                }
            }
            """;
        const string unsupportedResultDeclaration = """
            using System.Threading.Tasks;
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class UnsupportedResultCommand
            {
                [CliHandler]
                private async Task<string> Run()
                {
                    await Task.Yield();
                    return "unsupported";
                }
            }
            """;

        GeneratorResult asyncVoid = Generate(asyncVoidDeclaration);
        GeneratorResult unsupportedResult = Generate(unsupportedResultDeclaration);

        Assert.IsTrue(asyncVoid.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
        Assert.DoesNotContain(
            static source => source.HintName.Contains("AsyncVoidCommand", StringComparison.Ordinal),
            asyncVoid.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        Assert.IsTrue(unsupportedResult.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
        Assert.DoesNotContain(
            static source => source.HintName.Contains("UnsupportedResultCommand", StringComparison.Ordinal),
            unsupportedResult.RunResult.Results.SelectMany(static result => result.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-002")]
    public async Task Generate_UpdatesAliasesAndProducesStableUnchangedOutput()
    {
        GeneratorDriver driver = CreateDriver();
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview);
        SyntaxTree firstTree = CSharpSyntaxTree.ParseText(_validDeclaration, parseOptions, cancellationToken: TestContext.CancellationToken);
        CSharpCompilation firstInput = CreateCompilation(firstTree);
        driver = driver.RunGeneratorsAndUpdateCompilation(firstInput, out _, out _, TestContext.CancellationToken);
        string[] initialSources = GetGeneratedSources(driver);
        string[] initialHintNames = GetGeneratedHintNames(driver);

        driver = driver.RunGeneratorsAndUpdateCompilation(firstInput, out _, out _, TestContext.CancellationToken);
        Assert.AreSequenceEqual(initialSources, GetGeneratedSources(driver));
        Assert.AreSequenceEqual(initialHintNames, GetGeneratedHintNames(driver));

        string changedDeclaration = _validDeclaration.Replace(
            "Aliases = [\"c\"]",
            "Aliases = [\"duplicate\"]",
            StringComparison.Ordinal);
        CSharpCompilation changedInput = CreateCompilation(CSharpSyntaxTree.ParseText(changedDeclaration, parseOptions, cancellationToken: TestContext.CancellationToken));
        driver = driver.RunGeneratorsAndUpdateCompilation(changedInput, out Compilation changedOutput, out ImmutableArray<Diagnostic> diagnostics, TestContext.CancellationToken);
        Assert.IsFalse(diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.IsFalse(changedOutput.GetDiagnostics(TestContext.CancellationToken).Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Contains(static source => source.Contains("duplicate", StringComparison.Ordinal), GetGeneratedSources(driver));
        Assert.AreSequenceEqual(initialHintNames, GetGeneratedHintNames(driver));
        Assert.AreNotEqual(
            string.Join(Environment.NewLine, initialSources),
            string.Join(Environment.NewLine, GetGeneratedSources(driver)));

        Assembly changedFixture = EmitAndLoad(changedOutput);
        Type rootType = changedFixture.GetType("GeneratorFixture.Root", throwOnError: true)!;
        CommandModel changedModel = (CommandModel)rootType.GetMethod("CreateModel")!
            .Invoke(null, [null, false])!;
        InvocationResult newAlias = await new CliInvoker().InvokeAsync(
            changedModel, ["duplicate", "--count=3", "file.txt"], TestContext.CancellationToken)
            .ConfigureAwait(false);
        InvocationResult oldAlias = await new CliInvoker().InvokeAsync(
            changedModel, ["c", "--count=3", "file.txt"], TestContext.CancellationToken)
            .ConfigureAwait(false);
        Assert.AreEqual(InvocationOutcome.Completed, newAlias.Outcome);
        Assert.AreEqual(11, newAlias.ExitCode);
        Assert.AreEqual(InvocationOutcome.InvalidInput, oldAlias.Outcome);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-002")]
    public void Generate_RemovesPreviouslyGeneratedRootWhenIncrementalInputBecomesInvalid()
    {
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview);
        CSharpCompilation validInput = CreateCompilation(CSharpSyntaxTree.ParseText(
            _validDeclaration,
            parseOptions,
            cancellationToken: TestContext.CancellationToken));
        GeneratorDriver driver = CreateDriver(parseOptions)
            .RunGeneratorsAndUpdateCompilation(
                validInput,
                out _,
                out ImmutableArray<Diagnostic> validDiagnostics,
                TestContext.CancellationToken);
        Assert.IsFalse(validDiagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        string rootHintName = driver.GetRunResult().Results
            .SelectMany(static result => result.GeneratedSources)
            .Single(static source => source.HintName.Contains("Root", StringComparison.Ordinal)
                && source.SourceText.ToString().Contains("CreateModel", StringComparison.Ordinal))
            .HintName;
        Assert.Contains(rootHintName, GetGeneratedHintNames(driver));

        string invalidDeclaration = _validDeclaration.Replace(
            "public int Count { get; init; }",
            "public int Count { get; }",
            StringComparison.Ordinal);
        CSharpCompilation invalidInput = CreateCompilation(CSharpSyntaxTree.ParseText(
            invalidDeclaration,
            parseOptions,
            cancellationToken: TestContext.CancellationToken));
        driver = driver.RunGeneratorsAndUpdateCompilation(
            invalidInput,
            out Compilation invalidOutput,
            out ImmutableArray<Diagnostic> invalidDiagnostics,
            TestContext.CancellationToken);

        Assert.IsTrue(invalidDiagnostics.Any(static diagnostic =>
            diagnostic.Id == "MCLI002"
                && diagnostic.Severity == DiagnosticSeverity.Error
                && diagnostic.Location.IsInSource));
        Assert.DoesNotContain(rootHintName, GetGeneratedHintNames(driver));
        Assert.DoesNotContain(
            static source => source.HintName.Contains("Root", StringComparison.Ordinal)
                && source.SourceText.ToString().Contains("CreateModel", StringComparison.Ordinal),
            driver.GetRunResult().Results.SelectMany(static result => result.GeneratedSources));

        Compilation staleFactoryCall = AddSource(
            invalidOutput,
            "namespace GeneratorFixture; public static class StaleFactoryProbe { public static Mauve.Cli.Definitions.CommandModel Get() => Root.CreateModel(); }");
        Assert.Contains(
            static diagnostic => diagnostic.Id == "CS0117",
            GetCompilerErrors(staleFactoryCall));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-002")]
    public void Generate_InfersNamesSourceOrderAndCardinality()
    {
        const string declaration = """
            using System.Collections.Generic;
            using Mauve.Cli.Declarations;

            namespace InferenceFixture;

            [CliCommand(IsRoot = true)]
            [CliChild<HTTPServerCommand>]
            [CliChild<Version2Command>]
            public partial class UploadFilesCommand
            {
                [CliOption(IsRequired = true)]
                public IReadOnlyList<int> ItemIds { get; init; }

                [CliOption]
                public bool DryRun { get; init; }

                [CliArgument]
                public string InputFile { get; init; }

                [CliArgument(MinimumValues = 0)]
                public IReadOnlyList<string> ExtraPaths { get; init; }
            }

            [CliCommand(Description = "")]
            public partial class HTTPServerCommand
            {
            }

            [CliCommand]
            public partial class Version2Command
            {
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("InferenceFixture.UploadFilesCommand", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        Assert.AreEqual("upload-files", model.Root.Name);
        Assert.AreSequenceEqual(
            ["http-server", "version2"], [.. model.Root.Children.Select(static child => child.Name)]);
        Assert.AreEqual(string.Empty, model.Root.Children[0].Description);
        Assert.IsNull(model.Root.Children[1].Description);
        Assert.AreSequenceEqual(
            ["--item-ids", "--dry-run"], [.. model.Root.Options.Select(static option => option.Name)]);
        Assert.AreEqual(OptionArity.GreedyCollection, model.Root.Options[0].Arity);
        Assert.AreEqual(OptionArity.BooleanFlag, model.Root.Options[1].Arity);
        Assert.AreSequenceEqual(
            ["input-file", "extra-paths"], [.. model.Root.Positionals.Select(static positional => positional.Name)]);
        Assert.IsNull(model.Root.Positionals[1].MaximumValues);
        Assert.AreEqual(0, model.Root.Positionals[1].MinimumValues);

        ParseResult result = new CliParser().Parse(
            model,
            ["input.txt", "--item-ids", "1", "2", "3", "--item-ids", "4"]);
        Assert.AreEqual(ParseOutcome.Validated, result.Outcome);
        Assert.IsTrue(result.TryGetOptionValue(
            model.Root,
            model.Root.Options[0],
            out IReadOnlyList<int>? itemIds));
        Assert.AreSequenceEqual([1, 2, 3, 4], [.. itemIds!]);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    public void Generate_SupportsShortOnlyCountingOptions()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;

            namespace ShortOnlyFixture;

            [CliCommand(IsRoot = true)]
            public partial class RootCommand
            {
                [CliOption(ShortName = 'v', Arity = OptionArity.Counting)]
                public int Verbosity { get; init; }

                [CliOption(ShortName = 'c', ShortAliases = ['q'], Arity = OptionArity.Counting)]
                public int? NullableCount { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("ShortOnlyFixture.RootCommand", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        CliParser parser = new();

        ParseResult repeated = parser.Parse(model, ["-vv", "-q", "-c"]);
        ParseResult absent = parser.Parse(model, []);

        Assert.AreEqual(ParseOutcome.Validated, repeated.Outcome, string.Join(" | ", repeated.Diagnostics.Select(static diagnostic => diagnostic.ToString())));
        Assert.IsNull(model.Root.Options[0].LongName);
        Assert.AreEqual('v', model.Root.Options[0].ShortName);
        Assert.AreEqual('c', model.Root.Options[1].ShortName);
        Assert.AreSequenceEqual(['q'], [.. model.Root.Options[1].ShortAliases]);
        Assert.IsTrue(repeated.TryGetOptionValue(model.Root, model.Root.Options[0], out int verbosity));
        Assert.AreEqual(2, verbosity);
        Assert.IsTrue(repeated.TryGetOptionValue(model.Root, model.Root.Options[1], out int? nullableCount));
        Assert.AreEqual(2, nullableCount);
        Assert.IsTrue(absent.TryGetOptionValue(model.Root, model.Root.Options[0], out int absentVerbosity));
        Assert.AreEqual(0, absentVerbosity);
        Assert.IsTrue(absent.TryGetOptionValue(model.Root, model.Root.Options[1], out int? absentNullableCount));
        Assert.IsNull(absentNullableCount);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_RejectsDuplicateShortAliasesWithoutRegisteringRoot()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)]
            public partial class Root
            {
                [CliOption(ShortName = 'v', ShortAliases = ['q', 'q'])]
                public bool Verbose { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);

        Assert.Contains(
            static diagnostic => diagnostic.Id == "MCLI002"
                && diagnostic.Severity == DiagnosticSeverity.Error,
            generated.GeneratorDiagnostics);
        Assert.DoesNotContain(
            static source => source.SourceText.ToString().Contains("CreateModel", StringComparison.Ordinal),
            generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-002")]
    public void Generate_OrdersPartialMembersByCompilationSyntaxTreeThenSpan()
    {
        const string first = """
            using Mauve.Cli.Declarations;

            namespace PartialOrderFixture;

            [CliCommand(IsRoot = true)]
            public partial class RootCommand
            {
                [CliOption(IsRequired = true)]
                public string FirstTreeFirst { get; init; }

                [CliOption(IsRequired = true)]
                public string FirstTreeSecond { get; init; }
            }
            """;
        const string second = """
            using Mauve.Cli.Declarations;

            namespace PartialOrderFixture;

            public partial class RootCommand
            {
                [CliOption(IsRequired = true)]
                public string SecondTree { get; init; }
            }
            """;

        GeneratorResult generated = Generate(first, second);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("PartialOrderFixture.RootCommand", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        Assert.AreSequenceEqual(
            ["--first-tree-first", "--first-tree-second", "--second-tree"], [.. model.Root.Options.Select(static option => option.Name)]);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_ValidatesExplicitInferenceOverrides()
    {
        const string declaration = """
            using System.Collections.Generic;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;

            [CliCommand(IsRoot = true)]
            public partial class ToolCommand
            {
                [CliOption("--numbers", Arity = OptionArity.RepeatedSingleCollection, IsRequired = true)]
                public IReadOnlyList<int> Values { get; init; }

                [CliArgument(MinimumValues = 0, MaximumValues = -1)]
                public IReadOnlyList<string> Paths { get; init; }
            }
            """;
        const string invalidDeclaration = """
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;

            [CliCommand(IsRoot = true)]
            public partial class ToolCommand
            {
                [CliOption(Arity = OptionArity.BooleanFlag, IsRequired = true)]
                public string Value { get; init; }
            }
            """;
        const string invalidNameDeclaration = """
            using Mauve.Cli.Declarations;

            [CliCommand(IsRoot = true)]
            public partial class Command
            {
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("ToolCommand", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.AreEqual("--numbers", model.Root.Options[0].Name);
        Assert.AreEqual(OptionArity.RepeatedSingleCollection, model.Root.Options[0].Arity);
        Assert.AreEqual(0, model.Root.Positionals[0].MinimumValues);
        Assert.IsNull(model.Root.Positionals[0].MaximumValues);

        GeneratorResult invalid = Generate(invalidDeclaration);
        Assert.IsTrue(invalid.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
        GeneratorResult invalidName = Generate(invalidNameDeclaration);
        Assert.IsTrue(invalidName.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI001"));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_ReportsUnsupportedMembersAndEmitsNoInvalidRoot()
    {
        const string invalidDeclaration = """
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root
            {
                [CliOption(IsRequired = true)]
                public int Count { get; }
            }
            """;

        GeneratorResult generated = Generate(invalidDeclaration);
        Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
        Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal), generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_ReportsDuplicateSiblingAliasesAndEmitsNoRoot()
    {
        const string invalidDeclaration = """
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            [CliChild<First>]
            [CliChild<Second>]
            public partial class Root
            {
            }

            [CliCommand("first", Aliases = ["same"])]
            public partial class First
            {
            }

            [CliCommand("second", Aliases = ["same"])]
            public partial class Second
            {
            }
            """;

        GeneratorResult generated = Generate(invalidDeclaration);
        Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI003"));
        Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal), generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-14")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-003")]
    public async Task Generate_BuildsPackModelEquivalentToExplicitModel()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;
            using Mauve.Cli.Invocation;

            namespace GeneratorPackFixture;

            [CliCommand("fetch", IsRoot = true)]
            public partial class Root(NetworkPack network)
            {
                private readonly string _endpointAtConstruction = network.Endpoint;

                [CliHandler]
                private int Run()
                {
                    string address = network.Endpoint;
                    int count = network.Retry.Retries;
                    if (address != _endpointAtConstruction
                        || count != network.RetriesAtConstruction)
                    {
                        throw new System.InvalidOperationException("The generated pack values are unavailable.");
                    }

                    return address.Length + count;
                }
            }

            [CliOptionPack(Title = "Network", Description = "Network settings")]
            public partial class NetworkPack(RetryPack retry)
            {
                public RetryPack Retry { get; } = retry;
                public int RetriesAtConstruction { get; } = retry.Retries;

                [CliOption(IsRequired = true)]
                public string Endpoint { get; init; }
            }

            [CliOptionPack(Title = "Retry", Description = "Retry settings")]
            public partial class RetryPack
            {
                [CliOption(IsRequired = true)]
                public int Retries { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("GeneratorPackFixture.Root", throwOnError: true)!;
        CommandModel generatedModel = (CommandModel)rootType.GetMethod("CreateModel")!
            .Invoke(null, [null, false])!;
        CommandBuilder generatedBuilder = (CommandBuilder)rootType.GetMethod("CreateBuilder")!
            .Invoke(null, null)!;
        OptionDefinition manualOption = new("--profile", typeof(string), OptionArity.RequiredScalar);
        generatedBuilder.AddOption(manualOption);
        CommandModel generatedWithManualOption = CommandModel.Create(generatedBuilder);
        ParseResult generatedWithManualOptionResult = new CliParser().Parse(
            generatedWithManualOption,
            ["--endpoint=https://example.test", "--retries=2", "--profile=fast"]);
        OptionDefinition generatedEndpoint = generatedModel.Root.Options.Single(static option => option.Name == "--endpoint");
        OptionDefinition generatedRetries = generatedModel.Root.Options.Single(static option => option.Name == "--retries");
        InvocationResult generatedInvocation = await new CliInvoker().InvokeAsync(
            generatedModel,
            ["--endpoint=https://example.test", "--retries=2"], TestContext.CancellationToken).ConfigureAwait(false);
        ParseResult generatedResult = generatedInvocation.ParseResult!;

        OptionDefinition endpoint = new("--endpoint", typeof(string), OptionArity.RequiredScalar, isRequired: true);
        OptionDefinition retries = new("--retries", typeof(int), OptionArity.RequiredScalar, isRequired: true);
        OptionPackBuilder retryPack = new OptionPackBuilder().AddOption(retries);
        OptionPackBuilder networkPack = new OptionPackBuilder()
            .AddOption(endpoint)
            .AddPack("retry", retryPack, "Retry", "Retry settings");
        CommandModel explicitModel = CommandModel.Create(
            new CommandBuilder("fetch")
                .AddPack("network", networkPack, "Network", "Network settings")
                .SetHandler((context, _) =>
                {
                    OptionPackContext network = context.GetOptionPack("network");
                    OptionPackContext retry = network.GetNestedPack("retry");
                    return network.TryGetOptionValue(endpoint, out string? address)
                        && retry.TryGetOptionValue(retries, out int count)
                            ? address!.Length + count
                            : throw new InvalidOperationException("The explicit pack values are unavailable.");
                }));
        InvocationResult explicitInvocation = await new CliInvoker().InvokeAsync(
            explicitModel,
            ["--endpoint=https://example.test", "--retries=2"], TestContext.CancellationToken).ConfigureAwait(false);
        ParseResult explicitResult = explicitInvocation.ParseResult!;

        Assert.AreEqual(InvocationOutcome.Completed, generatedInvocation.Outcome);
        Assert.AreEqual(explicitInvocation.Outcome, generatedInvocation.Outcome);
        Assert.AreEqual(explicitInvocation.ExitCode, generatedInvocation.ExitCode);
        Assert.AreEqual(ParseOutcome.Validated, generatedResult.Outcome);
        Assert.AreEqual(explicitResult.Outcome, generatedResult.Outcome);
        Assert.IsTrue(generatedResult.TryGetOptionValue(generatedModel.Root, generatedEndpoint, out string? generatedAddress));
        Assert.IsTrue(generatedResult.TryGetOptionValue(generatedModel.Root, generatedRetries, out int generatedCount));
        Assert.IsTrue(explicitResult.TryGetOptionValue(explicitModel.Root, endpoint, out string? explicitAddress));
        Assert.IsTrue(explicitResult.TryGetOptionValue(explicitModel.Root, retries, out int explicitCount));
        Assert.AreEqual(explicitAddress, generatedAddress);
        Assert.AreEqual(explicitCount, generatedCount);
        Assert.IsTrue(generatedWithManualOptionResult.TryGetOptionValue(
            generatedWithManualOption.Root,
            manualOption,
            out string? profile));
        Assert.AreEqual("fast", profile);
        Assert.AreSequenceEqual(
            [.. explicitResult.SelectedCommand!.Path], [.. generatedResult.SelectedCommand!.Path]);
        Assert.AreSequenceEqual(
            [.. HelpDocument.Create(explicitModel).OptionGroups.Select(static group => group.Title)], [.. HelpDocument.Create(generatedModel).OptionGroups.Select(static group => group.Title)]);
        Assert.AreSequenceEqual(
            [.. HelpDocument.Create(explicitModel).OptionGroups.Select(static group => group.Description)],
            [.. HelpDocument.Create(generatedModel).OptionGroups.Select(static group => group.Description)]);

        string[] convertedArguments = ["--endpoint=https://example.test", "--retries=two"];
        CliHostOptions conversionOptions = new(converters: new ConverterRegistryBuilder()
            .Register(static (text, _) => text == "two"
                ? ValueConversion.FromValue(2)
                : ValueConversion.Failure<int>("invalid"))
            .Build());
        InvocationResult generatedConverted = await new CliInvoker().InvokeAsync(
            generatedModel, convertedArguments, conversionOptions, TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult explicitConverted = await new CliInvoker().InvokeAsync(
            explicitModel, convertedArguments, conversionOptions, TestContext.CancellationToken).ConfigureAwait(false);
        Assert.AreEqual(InvocationOutcome.Completed, generatedConverted.Outcome);
        Assert.AreEqual(explicitConverted.Outcome, generatedConverted.Outcome);
        Assert.AreEqual(explicitInvocation.ExitCode, generatedConverted.ExitCode);
        Assert.AreEqual(explicitConverted.ExitCode, generatedConverted.ExitCode);

        ParseResult generatedUnregistered = new CliParser().Parse(generatedModel, convertedArguments);
        ParseResult explicitUnregistered = new CliParser().Parse(explicitModel, convertedArguments);
        Assert.AreEqual(ParseOutcome.Invalid, generatedUnregistered.Outcome);
        Assert.AreEqual(ParseDiagnosticCode.InvalidValue, generatedUnregistered.Diagnostics.Single().Code);
        AssertDiagnosticsMatch(generatedUnregistered, explicitUnregistered);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-14")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-003")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-005")]
    public async Task Generate_InjectsInvocationLocalNestedPacksWithoutConstructingDuringParsing()
    {
        const string declaration = """
            using System;
            using System.Collections.Concurrent;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading;
            using System.Threading.Tasks;
            using Mauve.Cli.Completion;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;
            using Mauve.Cli.Help;
            using Mauve.Cli.Invocation;
            using Mauve.Cli.Parsing;

            namespace PackIsolationFixture;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Network network)
            {
                public static int Created;
                private readonly int _id = Interlocked.Increment(ref Created);

                [CliHandler]
                private async Task<int> Run()
                {
                    string name = network.Name;
                    int retries = network.Retry.Retries;
                    IReadOnlyList<string> tags = network.Tags;
                    string? label = network.Label;
                    await Fixture.ArriveAsync();
                    if (network.Name != name || network.Retry.Retries != retries
                        || !network.Tags.SequenceEqual(tags)
                        || network.Label != label)
                    {
                        throw new InvalidOperationException("Pack values changed across invocations.");
                    }

                    Fixture.Results[name] = (_id, network.Id, network.Retry.Id, retries, label, tags);
                    return retries;
                }
            }

            [CliOptionPack]
            public partial class Network(Retry retry)
            {
                public static int Created;
                public int Id { get; } = Interlocked.Increment(ref Created);
                public Retry Retry { get; } = retry;

                [CliOption(IsRequired = true)]
                public string Name { get; init; }

                [CliOption]
                public string? Label { get; init; }

                [CliOption(IsRequired = true)]
                public IReadOnlyList<string> Tags { get; init; }
            }

            [CliOptionPack]
            public partial class Retry
            {
                public static int Created;
                public int Id { get; } = Interlocked.Increment(ref Created);

                [CliOption(IsRequired = true)]
                public int Retries { get; init; }
            }

            public static class Fixture
            {
                private static readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
                private static int _arrived;
                public static ConcurrentDictionary<string, (int Root, int Network, int Retry, int Count, string? Label, IReadOnlyList<string> Tags)> Results { get; } = new();

                public static Task ArriveAsync()
                {
                    if (Interlocked.Increment(ref _arrived) == 2)
                    {
                        Ready.SetResult();
                    }

                    return Ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                }

                public static async Task<string> Run()
                {
                    CommandModel model = Root.CreateModel();
                    _ = HelpDocument.Create(model);
                    _ = await new CompletionService().CompleteAsync(new CompletionRequest(model, ["--na"], 0, 4));
                    ParseResult valid = new CliParser().Parse(model, ["--name=parsed", "--retries=3", "--tags=parsed"]);
                    ParseResult invalid = new CliParser().Parse(model, ["--name=missing-retries", "--tags=parsed"]);
                    InvocationResult rejected = await new CliInvoker().InvokeAsync(model, ["--name=missing-retries", "--tags=parsed"]);
                    if (valid.Outcome != ParseOutcome.Validated || invalid.Outcome == ParseOutcome.Validated
                        || rejected.Outcome == InvocationOutcome.Completed
                        || Root.Created != 0 || Network.Created != 0 || Retry.Created != 0)
                    {
                        throw new InvalidOperationException("Parsing or a rejected invocation constructed application objects.");
                    }

                    CliInvoker invoker = new();
                    Task<InvocationResult> first = invoker.InvokeAsync(model, ["--name=alpha", "--retries=1", "--label=first", "--tags=one"]).AsTask();
                    Task<InvocationResult> second = invoker.InvokeAsync(model, ["--name=beta", "--retries=2", "--tags=two"]).AsTask();
                    InvocationResult[] outcomes = await Task.WhenAll(first, second);
                    var alpha = Results["alpha"];
                    var beta = Results["beta"];
                    if (outcomes.Any(static outcome => outcome.Outcome != InvocationOutcome.Completed)
                        || outcomes[0].ExitCode != 1 || outcomes[1].ExitCode != 2
                        || alpha.Root == beta.Root || alpha.Network == beta.Network || alpha.Retry == beta.Retry
                        || alpha.Count != 1 || beta.Count != 2 || alpha.Label != "first" || beta.Label is not null
                        || ReferenceEquals(alpha.Tags, beta.Tags) || !alpha.Tags.SequenceEqual(["one"]) || !beta.Tags.SequenceEqual(["two"])
                        || Root.Created != 2 || Network.Created != 2 || Retry.Created != 2)
                    {
                        throw new InvalidOperationException("Pack instances or values were not isolated.");
                    }

                    return "isolated";
                }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type type = fixture.GetType("PackIsolationFixture.Fixture", throwOnError: true)!;
        Task<string> task = (Task<string>)type.GetMethod("Run")!.Invoke(null, null)!;

        Assert.AreEqual("isolated", await task.ConfigureAwait(false));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    public async Task Generate_OrdersInjectedPacksAndIgnoresParameterNames()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace PackOrderFixture;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(First first, Second second)
            {
                [CliHandler]
                private int Run() => first.Enabled && second.Forced ? 1 : 0;
            }

            [CliOptionPack(Title = "First")]
            public partial class First
            {
                [CliOption]
                public bool Enabled { get; init; }
            }

            [CliOptionPack(Title = "Second")]
            public partial class Second
            {
                [CliOption]
                public bool Forced { get; init; }
            }
            """;

        GeneratorResult original = Generate(declaration);
        GeneratorResult renamed = Generate(declaration
            .Replace("First first", "First renamed", StringComparison.Ordinal)
            .Replace("first.Enabled", "renamed.Enabled", StringComparison.Ordinal));
        AssertNoErrors(original);
        AssertNoErrors(renamed);
        Type firstRoot = EmitAndLoad(original.OutputCompilation).GetType("PackOrderFixture.Root", throwOnError: true)!;
        Type secondRoot = EmitAndLoad(renamed.OutputCompilation).GetType("PackOrderFixture.Root", throwOnError: true)!;
        CommandModel firstModel = (CommandModel)firstRoot.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        CommandModel secondModel = (CommandModel)secondRoot.GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        Assert.AreSequenceEqual(["--enabled", "--forced"], [.. firstModel.Root.Options.Select(static option => option.Name)]);
        Assert.AreSequenceEqual(
            [.. HelpDocument.Create(firstModel).OptionGroups.Select(static group => group.Key)],
            [.. HelpDocument.Create(secondModel).OptionGroups.Select(static group => group.Key)]);
        InvocationResult result = await new CliInvoker().InvokeAsync(
            secondModel, ["--enabled", "--forced"], TestContext.CancellationToken).ConfigureAwait(false);
        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual(1, result.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-14")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-003")]
    public async Task Generate_InitializesPackPropertiesAfterItsConstructor()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace PackConstructionFixture;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Network network)
            {
                [CliHandler]
                private int Run() => network.Enabled ? 1 : 0;
            }

            [CliOptionPack]
            public partial class Network
            {
                public Network() => _ = Enabled;

                [CliOption]
                public bool Enabled { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type root = EmitAndLoad(generated.OutputCompilation).GetType("PackConstructionFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;

        InvocationResult result = await new CliInvoker().InvokeAsync(model, ["--enabled"], TestContext.CancellationToken)
            .ConfigureAwait(false);
        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual(1, result.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-12")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-12-002")]
    public async Task Generate_ExposesRootPackInheritedOptionBeforeAndAfterChild()
    {
        const string declaration = """
            using System.Linq;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;
            using Mauve.Cli.Invocation;

            namespace InheritedPackFixture;

            [CliCommand("tool", IsRoot = true)]
            [CliChild<Show>]
            public partial class Root(Global global)
            {
                public Global Global { get; } = global;
            }

            [CliOptionPack]
            public partial class Global
            {
                [CliOption(IsRequired = true, Scope = OptionScope.Inherited)]
                public string Environment { get; init; }
            }

            [CliCommand]
            public partial class Show
            {
                [CliHandler]
                private int Run(CommandInvocationContext context)
                {
                    OptionDefinition option = context.ParseResult.SelectedPath[0].Options
                        .Single(static value => value.Name == "--environment");
                    return context.TryGetOptionValue(option, out string? value) && value == "dev" ? 7 : 0;
                }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type root = EmitAndLoad(generated.OutputCompilation).GetType("InheritedPackFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        CliInvoker invoker = new();
        InvocationResult before = await invoker.InvokeAsync(
            model, ["--environment=dev", "show"], TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult after = await invoker.InvokeAsync(
            model, ["show", "--environment=dev"], TestContext.CancellationToken).ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, before.Outcome);
        Assert.AreEqual(7, before.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, after.Outcome);
        Assert.AreEqual(7, after.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-14")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-002")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-003")]
    public void Generate_RejectsDuplicatePackAliasesWithoutRegisteringRoot()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(FirstPack first, SecondPack second)
            {
            }

            [CliOptionPack]
            public partial class FirstPack
            {
                [CliOption(IsRequired = true, Aliases = ["-x"])]
                public string First { get; init; }
            }

            [CliOptionPack]
            public partial class SecondPack
            {
                [CliOption(IsRequired = true, Aliases = ["-x"])]
                public string Second { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI003"));
        Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal), generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-14")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-002")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-003")]
    public void Generate_RejectsPackCyclesWithoutRegisteringRoot()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(FirstPack first)
            {
            }

            [CliOptionPack]
            public partial class FirstPack(SecondPack second)
            {
            }

            [CliOptionPack]
            public partial class SecondPack(FirstPack first)
            {
            }
            """;
        const string selfCycle = """
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Pack pack) { }

            [CliOptionPack]
            public partial class Pack(Pack nested) { }
            """;

        foreach (string source in new[] { declaration, selfCycle })
        {
            GeneratorResult generated = Generate(source);
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI003"));
            Assert.DoesNotContain(static generatedSource => generatedSource.HintName.Contains("Root", StringComparison.Ordinal), generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-14")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-002")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-003")]
    public async Task Generate_AllowsPackTypeReuseOnDisjointCommands()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            namespace PackReuseFixture;

            [CliCommand("tool", IsRoot = true)]
            [CliChild<First>]
            [CliChild<Second>]
            public partial class Root { }

            [CliCommand("first")]
            public partial class First(Shared pack)
            {
                [CliHandler]
                private int Run() => pack.Value;
            }

            [CliCommand("second")]
            public partial class Second(Shared pack)
            {
                [CliHandler]
                private int Run() => pack.Value;
            }

            [CliOptionPack]
            public partial class Shared
            {
                [CliOption(IsRequired = true)]
                public int Value { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type type = fixture.GetType("PackReuseFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)type.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        CliInvoker invoker = new();
        InvocationResult first = await invoker.InvokeAsync(model, ["first", "--value=7"], TestContext.CancellationToken).ConfigureAwait(false);
        InvocationResult second = await invoker.InvokeAsync(model, ["second", "--value=9"], TestContext.CancellationToken).ConfigureAwait(false);

        Assert.AreEqual(InvocationOutcome.Completed, first.Outcome);
        Assert.AreEqual(7, first.ExitCode);
        Assert.AreEqual(InvocationOutcome.Completed, second.Outcome);
        Assert.AreEqual(9, second.ExitCode);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-14")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-002")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-003")]
    public void Generate_RejectsDuplicateDirectPackTypesWithoutRegisteringRoot()
    {
        const string duplicateCommandPacks = """
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Pack first, Pack second) { }

            [CliOptionPack]
            public partial class Pack { }
            """;
        const string duplicateNestedPacks = """
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Outer outer) { }

            [CliOptionPack]
            public partial class Outer(Pack first, Pack second) { }

            [CliOptionPack]
            public partial class Pack { }
            """;

        foreach (string declaration in new[] { duplicateCommandPacks, duplicateNestedPacks })
        {
            GeneratorResult generated = Generate(declaration);
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI003"));
            Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal), generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_RejectsUnsupportedPackConstructorsWithoutRegisteringRoot()
    {
        const string unsupportedParameter = """
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Pack pack) { }

            [CliOptionPack]
            public partial class Pack(string value) { }
            """;
        const string ambiguousConstructors = """
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Pack pack) { }

            [CliOptionPack]
            public partial class Pack
            {
                public Pack() { }
                public Pack(Nested nested) { }
            }

            [CliOptionPack]
            public partial class Nested { }
            """;

        foreach (string declaration in new[] { unsupportedParameter, ambiguousConstructors })
        {
            GeneratorResult generated = Generate(declaration);
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
            Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal), generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-14")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-14-003")]
    public void Generate_RejectsUnsupportedPackPropertiesWithoutRegisteringRoot()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Pack pack) { }

            [CliOptionPack]
            public partial class Pack
            {
                [CliOption]
                public bool NotPartial { get; }

                [CliArgument]
                public string Positional { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        Assert.AreEqual(2, generated.GeneratorDiagnostics.Count(static diagnostic => diagnostic.Id == "MCLI002"));
        Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal), generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-15")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-15-004")]
    public async Task Generate_RegistersStandaloneAndRootMethodDirectives()
    {
        const string declaration = """
            using System.Threading;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Invocation;

            namespace DirectiveFixture;

            [CliCommand("tool", IsRoot = true)]
            [CliDirective<DebugDirective>]
            public partial class Root
            {
                [CliDirective("version")]
                private DirectiveResult Version(CancellationToken cancellationToken)
                    => cancellationToken.CanBeCanceled
                        ? DirectiveResult.StopProcessing(9)
                        : DirectiveResult.StopProcessing(8);
            }

            [CliDirective]
            public partial class DebugDirective
            {
                public static string? Captured { get; private set; }

                [CliOption(IsRequired = true)]
                public partial string Text { get; }

                [CliHandler]
                private DirectiveResult Run()
                {
                    Captured = Text;
                    return DirectiveResult.ContinueProcessing;
                }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type rootType = fixture.GetType("DirectiveFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)rootType.GetMethod("CreateModel")!
            .Invoke(null, [null, false])!;
        InvocationResult result = await new CliInvoker()
            .InvokeAsync(model, ["[debug:first]", "[version]", "[debug:last]"], TestContext.CancellationToken)
            .ConfigureAwait(false);
        Type directiveType = fixture.GetType("DirectiveFixture.DebugDirective", throwOnError: true)!;

        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual(9, result.ExitCode);
        Assert.AreEqual("first", directiveType.GetProperty("Captured")!.GetValue(null));
        Assert.HasCount(3, result.ParseResult!.Directives);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-15")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-15-004")]
    public void Generate_RejectsInvalidDirectiveDeclarationsWithoutRegisteringRoot()
    {
        string[] declarations =
        [
            """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)]
            [CliDirective<Directive>]
            public partial class Root { }

            [CliDirective]
            public partial class Directive
            {
                [CliOption]
                public int Value { get; init; }

                [CliHandler]
                private int Run() => Value;
            }
            """,
            """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)]
            public partial class Root
            {
                [CliDirective("version")]
                private string Version() => "unsupported";
            }
            """
        ];

        foreach (string declaration in declarations)
        {
            GeneratorResult generated = Generate(declaration);
            Assert.Contains(
                static diagnostic => diagnostic.Id == "MCLI002"
                    && diagnostic.Severity == DiagnosticSeverity.Error,
                generated.GeneratorDiagnostics);
            Assert.DoesNotContain(
                static source => source.HintName.Contains("Root", StringComparison.Ordinal)
                    && source.SourceText.ToString().Contains("CreateModel", StringComparison.Ordinal),
                generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-001")]
    public async Task Generate_BindsTypeAndPropertyConvertersEnumsAndOrderedUnions()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Globalization;
            using Mauve.Cli.Conversion;
            using Mauve.Cli.Declarations;
            namespace ConversionFixture;

            [CliConverter<CodeConverter>]
            public readonly record struct Code(int Value);
            public sealed class CodeConverter : ICliValueConverter<Code>
            {
                public static ValueConversion<Code> Convert(string value, ConversionContext context)
                    => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                        ? ValueConversion.FromValue(new Code(number)) : ValueConversion.Failure<Code>("code.invalid");
            }
            public sealed class HexConverter : ICliValueConverter<int>
            {
                public static ValueConversion<int> Convert(string value, ConversionContext context)
                    => int.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int number)
                        ? ValueConversion.FromValue(number) : ValueConversion.Failure<int>("hex.invalid");
            }
            [CliConverter<TokenConverter>]
            public sealed record Token(string Value);
            public sealed class TokenConverter : ICliValueConverter<Token>
            {
                public static ValueConversion<Token> Convert(string value, ConversionContext context)
                    => ValueConversion.FromValue(new Token(value));
            }
            public sealed class NullableCodeConverter : ICliValueConverter<Code?>
            {
                public static ValueConversion<Code?> Convert(string value, ConversionContext context)
                    => value == "none" ? ValueConversion.FromValue<Code?>(null)
                        : ValueConversion.FromValue<Code?>(new Code(7));
            }
            public enum Mode { Slow, Fast }
            public union Choice(int, string);
            [CliCommand(IsRoot = true)]
            [CliDirective<CodeDirective>]
            public partial class Root
            {
                [CliOption(IsRequired = true)] public Code Code { get; init; }
                [CliOption(IsRequired = true)] [CliConverter<HexConverter>] public int Hex { get; init; }
                [CliOption(IsRequired = true)] public Mode? Mode { get; init; }
                [CliOption(IsRequired = true)] public Choice Choice { get; init; }
                [CliOption] public Token? Token { get; init; }
                [CliOption] [CliConverter<NullableCodeConverter>] public IReadOnlyList<Code?> OptionalCodes { get; init; }
                [CliArgument] public IReadOnlyList<Code?> Codes { get; init; }
                [CliHandler]
                private int Run() => Code.Value + Hex + (int)Mode!.Value + Codes[0]!.Value.Value
                    + (Choice.Value is int number ? number : -1000)
                    + (Token?.Value.Length ?? 0);
            }
            [CliDirective]
            public partial class CodeDirective
            {
                [CliOption(IsRequired = true)] [CliConverter<CodeConverter>] public partial Code Code { get; }
                [CliHandler] private int Run() => Code.Value;
            }
            public static class Host
            {
                public static int Run()
                    => Mauve.Cli.Invocation.CliInvoker.Run<Root>(
                        ["--code=12", "--hex=FF", "--mode=Fast", "--choice=42", "23"],
                        new Mauve.Cli.Invocation.CliHostOptions(converters:
                            new ConverterRegistryBuilder().Register<int>(static (_, _) => ValueConversion.FromValue(17)).Build()));
            }
            """;
        GeneratorResult generated = Generate(source);
        AssertNoErrors(generated);
        Assembly fixture = EmitAndLoad(generated.OutputCompilation);
        Type root = fixture.GetType("ConversionFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        InvocationResult result = await new CliInvoker().InvokeAsync(
            model, ["--code=12", "--hex=FF", "--mode=Fast", "--choice=42", "23"], TestContext.CancellationToken).ConfigureAwait(false);
        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual(333, result.ExitCode);
        Assert.AreEqual(308, fixture.GetType("ConversionFixture.Host", throwOnError: true)!.GetMethod("Run")!.Invoke(null, null));
        InvocationResult reference = await new CliInvoker().InvokeAsync(
            model, ["--code=12", "--hex=FF", "--mode=Fast", "--choice=42", "--token=abc", "23"],
            TestContext.CancellationToken).ConfigureAwait(false);
        Assert.AreEqual(336, reference.ExitCode);
        ParseResult nullableElements = new CliParser().Parse(model,
            ["--code=12", "--hex=FF", "--mode=Fast", "--choice=42", "--optional-codes=none", "--optional-codes=7", "23"]);
        Assert.AreEqual(ParseOutcome.Validated, nullableElements.Outcome);
        Assert.IsTrue(nullableElements.TryGetOptionValue(model.Root, model.Root.Options[5], out System.Collections.IEnumerable? nullableCodes));
        Assert.IsNull(nullableCodes!.Cast<object?>().First());
        InvocationResult directive = await new CliInvoker().InvokeAsync(
            model, ["[code:7]"], TestContext.CancellationToken).ConfigureAwait(false);
        Assert.AreEqual(7, directive.ExitCode);
        ParseResult invalid = new CliParser().Parse(model, ["--code=bad", "--hex=FF", "--mode=Fast", "--choice=42", "23"]);
        Assert.AreEqual(ParseOutcome.Invalid, invalid.Outcome);
        Assert.IsEmpty(invalid.Values);

        GeneratorResult unchanged = Generate(source);
        Assert.AreSequenceEqual(
            generated.RunResult.Results.SelectMany(static result => result.GeneratedSources).Select(static result => result.SourceText.ToString()),
            unchanged.RunResult.Results.SelectMany(static result => result.GeneratedSources).Select(static result => result.SourceText.ToString()));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_RejectsMismatchedProvidersAndCustomUnionDiscovery()
    {
        const string mismatched = """
            using Mauve.Cli.Conversion;
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root
            {
                [CliOption(IsRequired = true)] [CliConverter<TextConverter>] public int Value { get; init; }
            }
            public sealed class TextConverter : ICliValueConverter<string>
            {
                public static ValueConversion<string> Convert(string value, ConversionContext context)
                    => ValueConversion.FromValue(value);
            }
            """;
        const string customUnion = """
            using Mauve.Cli.Declarations;
            using System.Runtime.CompilerServices;
            [Union]
            public struct Custom : IUnion
            {
                public Custom(int value) { Value = value; }
                public object? Value { get; }
            }
            [CliCommand(IsRoot = true)] public partial class Root
            {
                [CliOption(IsRequired = true)] public Custom Value { get; init; }
            }
            """;
        foreach (string source in new[] { mismatched, customUnion })
        {
            GeneratorResult generated = Generate(source);
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
            Assert.IsEmpty(generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-007")]
    public async Task Generate_InfersRequiredAndConstantDefaultsForCommandsAndPacks()
    {
        const string declaration = """
            using System;
            using System.ComponentModel.DataAnnotations;
            using System.Linq;
            using Mauve.Cli.Declarations;
            using Mauve.Cli.Definitions;
            using Mauve.Cli.Invocation;

            namespace DefaultFixture;
            public enum Mode { Fast = 2, Slow = 3 }

            [CliCommand("tool", IsRoot = true)]
            public partial class Root(Pack pack)
            {
                public static string? Observed { get; private set; }

                [Required]
                [CliOption]
                public string Name { get; init; }

                [Required]
                [CliOption(IsRequired = false)]
                public required string? Override { get; init; }

                [CliOption]
                public string Title { get; init; } = "default value";

                [CliOption]
                public int Count { get; init; } = 42;

                [CliOption]
                public Mode Mode { get; init; } = Mode.Fast;

                [CliOption(Arity = OptionArity.RequiredScalar)]
                public bool Switch { get; init; } = true;

                [CliOption(IsSensitive = true)]
                public string Secret { get; init; } = "secret-default";

                [CliOption(IsRequired = true)]
                public string Inert { get; init; } = "inert-default";

                [CliArgument(MinimumValues = 0)]
                [Required]
                public required string Path { get; init; } = "fallback";

                [CliHandler]
                private int Run(CommandInvocationContext context)
                {
                    var title = context.ParseResult.Values.Single(value => value.Option?.Name == "--title");
                    Observed = $"{Name}|{Override ?? "(absent)"}|{Title}|{Count}|{Mode}|{Switch}|{Secret}|{Inert}|{Path}|{pack.Tenant}|{title.Origin}|{title.Presence}";
                    return 0;
                }
            }

            [CliOptionPack]
            public partial class Pack
            {
                [CliOption]
                public required string Tenant { get; init; }
            }
            """;

        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type root = EmitAndLoad(generated.OutputCompilation).GetType("DefaultFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        OptionDefinition name = model.Root.Options.Single(static option => option.Name == "--name");
        OptionDefinition tenant = model.Root.Options.Single(static option => option.Name == "--tenant");
        OptionDefinition optional = model.Root.Options.Single(static option => option.Name == "--override");
        OptionDefinition title = model.Root.Options.Single(static option => option.Name == "--title");
        Assert.IsTrue(name.IsRequired);
        Assert.IsTrue(tenant.IsRequired);
        Assert.IsFalse(optional.IsRequired);
        Assert.AreEqual(0, model.Root.Positionals[0].MinimumValues);
        Assert.AreEqual(DefaultValuePolicy.Constant, title.DefaultValuePolicy);
        Assert.AreEqual("default value", title.DefaultValue);
        Assert.AreEqual("Fast", model.Root.Options.Single(static option => option.Name == "--mode").DefaultDisplay);
        Assert.AreEqual("true", model.Root.Options.Single(static option => option.Name == "--switch").DefaultDisplay);

        string help = HelpTextRenderer.Render(HelpDocument.Create(model));
        Assert.Contains("default value", help);
        Assert.DoesNotContain("secret-default", help);
        Assert.DoesNotContain("inert-default", help);
        Assert.AreNotEqual(ParseOutcome.Validated, new CliParser().Parse(model, []).Outcome);
        Assert.AreNotEqual(ParseOutcome.Validated, new CliParser().Parse(model, ["--name=alice", "--tenant=west"]).Outcome);

        InvocationResult result = await new CliInvoker().InvokeAsync(
            model, ["--name=alice", "--tenant=west", "--inert=given"], TestContext.CancellationToken).ConfigureAwait(false);
        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual("alice|(absent)|default value|42|Fast|True|secret-default|given|fallback|west|Default|Absent",
            root.GetProperty("Observed")!.GetValue(null));

        result = await new CliInvoker().InvokeAsync(
            model, ["--name=alice", "--tenant=west", "--inert=given", "--title=changed", "input"],
            TestContext.CancellationToken).ConfigureAwait(false);
        Assert.AreEqual(InvocationOutcome.Completed, result.Outcome);
        Assert.AreEqual("alice|(absent)|changed|42|Fast|True|secret-default|given|input|west|Explicit|WithValue",
            root.GetProperty("Observed")!.GetValue(null));
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-007")]
    public void Generate_RequiresPositionalWithRequiredModifier()
    {
        const string declaration = """
            using Mauve.Cli.Declarations;
            [CliCommand("tool", IsRoot = true)]
            public partial class Root {
                [CliArgument] public required string Value { get; init; }
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type root = EmitAndLoad(generated.OutputCompilation).GetType("Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.AreEqual(1, model.Root.Positionals[0].MinimumValues);
        Assert.AreNotEqual(ParseOutcome.Validated, new CliParser().Parse(model, []).Outcome);
        Assert.AreEqual(ParseOutcome.Validated, new CliParser().Parse(model, ["value"]).Outcome);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-007")]
    public void Generate_UsesTypedInvariantConstantDisplaysAndNullableDefaults()
    {
        const string declaration = """
            using System;
            using Mauve.Cli.Declarations;
            namespace ConstantFixture;
            public enum Level { Low = 1, High = 2 }
            [CliCommand("tool", IsRoot = true)]
            public partial class Root {
                [CliOption] public char Letter { get; init; } = 'x';
                [CliOption] public decimal Price { get; init; } = 0.1234567890123456789012345678m;
                [CliOption] public double Number { get; init; } = 9007199254740993L;
                [CliOption] public Level Level { get; init; } = (Level)5;
                [CliOption] public Guid? Id { get; init; } = null;
                [CliOption] public string? Text { get; init; } = null;
                [CliOption] public decimal CharacterNumber { get; init; } = 'a';
                [CliOption] public float Infinity { get; init; } = float.PositiveInfinity;
            }
            """;
        GeneratorResult generated = Generate(declaration);
        AssertNoErrors(generated);
        Type root = EmitAndLoad(generated.OutputCompilation).GetType("ConstantFixture.Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.AreEqual('x', model.Root.Options[0].DefaultValue);
        Assert.AreEqual("x", model.Root.Options[0].DefaultDisplay);
        Assert.AreEqual(0.1234567890123456789012345678m, model.Root.Options[1].DefaultValue);
        Assert.AreEqual("0.1234567890123456789012345678", model.Root.Options[1].DefaultDisplay);
        Assert.AreEqual(9007199254740992d, model.Root.Options[2].DefaultValue);
        Assert.AreEqual("9007199254740992", model.Root.Options[2].DefaultDisplay);
        Assert.AreEqual("5", model.Root.Options[3].DefaultDisplay);
        Assert.IsNull(model.Root.Options[4].DefaultValue);
        Assert.AreEqual("null", model.Root.Options[4].DefaultDisplay);
        Assert.AreEqual("null", model.Root.Options[5].DefaultDisplay);
        Assert.AreEqual(97m, model.Root.Options[6].DefaultValue);
        Assert.AreEqual("97", model.Root.Options[6].DefaultDisplay);
        Assert.AreEqual(float.PositiveInfinity, model.Root.Options[7].DefaultValue);
        Assert.AreEqual(ParseOutcome.Validated, new CliParser().Parse(model, []).Outcome);
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-007")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-004")]
    public void Generate_RejectsUnsupportedInitializersAndUnsafeRequiredMembers()
    {
        string[] declarations =
        [
            """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root {
                [CliOption] public string Value { get; init; } = System.Guid.NewGuid().ToString();
            }
            """,
            """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root {
                [CliOption] public bool Flag { get; init; } = true;
            }
            """,
            """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root {
                [CliOption] public string Value { get; init; } = null!;
            }
            """,
            """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root {
                public required string Unbound { get; init; }
            }
            """,
            """
            using Mauve.Cli.Declarations;
            public class Base { public required string Unbound { get; init; } }
            [CliCommand(IsRoot = true)] public partial class Root : Base { }
            """,
            """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root {
                [CliOption] public required string Value { get; init; }
                [CliDirective("version")] private int Version() => 0;
            }
            """,
            """
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] [CliDirective<Directive>] public partial class Root { }
            [CliDirective] public partial class Directive {
                [CliOption(IsRequired = true)] public partial int Value { get; }
                public bool TryGetValue(out int value) { value = 0; return true; }
                [CliHandler] private int Run() => Value;
            }
            """
        ];
        foreach (string declaration in declarations)
        {
            GeneratorResult generated = Generate(declaration);
            Assert.IsTrue(generated.GeneratorDiagnostics.Any(static diagnostic => diagnostic.Id == "MCLI002"));
            Assert.DoesNotContain(static source => source.HintName.Contains("Root", StringComparison.Ordinal),
                generated.RunResult.Results.SelectMany(static result => result.GeneratedSources));
        }
    }

    [TestMethod]
    [TestProperty(MSTestMetadata.Feature, "FEAT-11")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-002")]
    [TestProperty(MSTestMetadata.Requirement, "FEAT-11-007")]
    public void Generate_UpdatesInitializerAndRequiredAttributeEdits()
    {
        const string declaration = """
            using System.ComponentModel.DataAnnotations;
            using Mauve.Cli.Declarations;
            [CliCommand(IsRoot = true)] public partial class Root {
                [CliOption] public string Value { get; init; } = "first";
            }
            """;
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview);
        CSharpCompilation input = CreateCompilation(CSharpSyntaxTree.ParseText(declaration, parseOptions, cancellationToken: TestContext.CancellationToken));
        GeneratorDriver driver = CreateDriver(parseOptions).RunGenerators(input, TestContext.CancellationToken);
        string[] initial = GetGeneratedSources(driver);
        driver = driver.RunGenerators(input, TestContext.CancellationToken);
        Assert.AreSequenceEqual(initial, GetGeneratedSources(driver));

        string edited = declaration.Replace("\"first\"", "\"second\"", StringComparison.Ordinal)
            .Replace("[CliOption]", "[Required] [CliOption]", StringComparison.Ordinal);
        CSharpCompilation changed = CreateCompilation(CSharpSyntaxTree.ParseText(edited, parseOptions, cancellationToken: TestContext.CancellationToken));
        driver = driver.RunGeneratorsAndUpdateCompilation(changed, out Compilation output, out _, TestContext.CancellationToken);
        Assert.IsEmpty(GetCompilerErrors(output));
        Assert.AreNotEqual(string.Join("\n", initial), string.Join("\n", GetGeneratedSources(driver)));
        Type root = EmitAndLoad(output).GetType("Root", throwOnError: true)!;
        CommandModel model = (CommandModel)root.GetMethod("CreateModel")!.Invoke(null, [null, false])!;
        Assert.IsTrue(model.Root.Options[0].IsRequired);
        Assert.AreEqual("second", model.Root.Options[0].DefaultValue);
    }

    private GeneratorResult Generate(params string[] sources)
    {
        CSharpParseOptions parseOptions = new(LanguageVersion.Preview, DocumentationMode.Parse);
        CSharpCompilation compilation = CreateCompilation(
            [.. sources.Select(source => CSharpSyntaxTree.ParseText(
                source, parseOptions, cancellationToken: TestContext.CancellationToken))]);
        GeneratorDriver driver = CreateDriver(parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(
            compilation,
            out Compilation output,
            out ImmutableArray<Diagnostic> diagnostics,
            TestContext.CancellationToken);
        return new GeneratorResult(driver.GetRunResult(), output, diagnostics);
    }

    private static CSharpGeneratorDriver CreateDriver(CSharpParseOptions? parseOptions = null)
    {
        return CSharpGeneratorDriver.Create(
            [new CliModelGenerator().AsSourceGenerator()],
            parseOptions: parseOptions ?? new CSharpParseOptions(LanguageVersion.Preview));
    }

    private static CSharpCompilation CreateCompilation(params SyntaxTree[] trees)
    {
        return CSharpCompilation.Create(
            "GeneratorFixture",
            trees,
            GetReferences(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true,
                nullableContextOptions: NullableContextOptions.Enable));
    }

    private static MetadataReference[] GetReferences()
    {
        string trustedAssemblies = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        return
        [
            .. trustedAssemblies.Split(Path.PathSeparator)
                .Select(static path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(CommandModel).Assembly.Location))
        ];
    }

    private Compilation AddSource(Compilation compilation, string source)
    {
        return compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
            source,
            new CSharpParseOptions(LanguageVersion.Preview),
            cancellationToken: TestContext.CancellationToken));
    }

    private Diagnostic[] GetCompilerErrors(Compilation compilation)
    {
        return [.. compilation.GetDiagnostics(TestContext.CancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];
    }

    private Assembly EmitAndLoad(Compilation compilation)
    {
        using MemoryStream assemblyStream = new();
        EmitResult emit = compilation.Emit(assemblyStream, cancellationToken: TestContext.CancellationToken);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return Assembly.Load(assemblyStream.ToArray());
    }

    private static string[] GetGeneratedSources(GeneratorDriver driver)
    {
        return [.. driver.GetRunResult().Results
            .SelectMany(static result => result.GeneratedSources)
            .OrderBy(static source => source.HintName, StringComparer.Ordinal)
            .Select(static source => source.SourceText.ToString())];
    }

    private static string[] GetGeneratedHintNames(GeneratorDriver driver)
    {
        return [.. driver.GetRunResult().Results
            .SelectMany(static result => result.GeneratedSources)
            .Select(static source => source.HintName)
            .OrderBy(static hintName => hintName, StringComparer.Ordinal)];
    }

    private static void AssertDiagnosticsMatch(ParseResult actual, ParseResult expected)
    {
        Assert.AreEqual(actual.Outcome, expected.Outcome);
        Assert.HasCount(actual.Diagnostics.Count, expected.Diagnostics);

        for (int index = 0; index < actual.Diagnostics.Count; index++)
        {
            ParseDiagnostic actualDiagnostic = actual.Diagnostics[index];
            ParseDiagnostic expectedDiagnostic = expected.Diagnostics[index];
            Assert.AreEqual(actualDiagnostic.Code, expectedDiagnostic.Code);
            Assert.AreEqual(actualDiagnostic.Message, expectedDiagnostic.Message);
            Assert.AreEqual(actualDiagnostic.TokenIndex, expectedDiagnostic.TokenIndex);
            Assert.AreEqual(actualDiagnostic.ValueTokenIndex, expectedDiagnostic.ValueTokenIndex);
            Assert.AreEqual(actualDiagnostic.ValueOffset, expectedDiagnostic.ValueOffset);
            Assert.AreEqual(actualDiagnostic.DefinitionName, expectedDiagnostic.DefinitionName);
            Assert.AreSequenceEqual(actualDiagnostic.DefinitionPath, expectedDiagnostic.DefinitionPath);
            Assert.AreEqual(actualDiagnostic.FailureCode, expectedDiagnostic.FailureCode);
            Assert.AreEqual(actualDiagnostic.ToString(), expectedDiagnostic.ToString());
        }
    }

    private sealed class TrackingXmlReferenceResolver(string xml) : XmlReferenceResolver
    {
        public int ResolveCount { get; private set; }

        public int OpenReadCount { get; private set; }

        public override string? ResolveReference(string path, string? baseFilePath)
        {
            _ = baseFilePath;
            ResolveCount++;
            return path;
        }

        public override Stream OpenRead(string resolvedPath)
        {
            _ = resolvedPath;
            OpenReadCount++;
            return new MemoryStream(Encoding.UTF8.GetBytes(xml));
        }

        public override bool Equals(object? other) => ReferenceEquals(this, other);

        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }

    private void AssertNoErrors(GeneratorResult generated)
    {
        Diagnostic[] generatorErrors = [.. generated.GeneratorDiagnostics
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];
        Diagnostic[] compilationErrors = [.. generated.OutputCompilation.GetDiagnostics(TestContext.CancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];
        Assert.IsEmpty(generatorErrors, string.Join(Environment.NewLine, generatorErrors));
        Assert.IsEmpty(compilationErrors, string.Join(Environment.NewLine, compilationErrors));
    }

    private static string HashContent(string content)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private sealed class MemoryAdditionalText(string path, string content) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default)
            => SourceText.From(content, Encoding.UTF8);
    }

    private sealed class IncludeOptionsProvider(string root, params (string Original, string Snapshot, string Hash)[] entries)
        : AnalyzerConfigOptionsProvider
    {
        public IncludeOptionsProvider(string root, string original, string snapshot, string hash)
            : this(root, (original, snapshot, hash))
        {
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new IncludeOptions(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.MSBuildProjectDirectory"] = root
            });

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new IncludeOptions([]);

        public override AnalyzerConfigOptions GetOptions(AdditionalText text)
        {
            (string original, string snapshot, string hash) = entries
                .FirstOrDefault(candidate => string.Equals(text.Path, candidate.Snapshot, StringComparison.Ordinal));
            return new IncludeOptions(snapshot is not null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["build_metadata.AdditionalFiles.MauveCliOriginalPath"] = original,
                    ["build_metadata.AdditionalFiles.MauveCliContentHash"] = hash
                }
                : []);
        }
    }

    private sealed class IncludeOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    private sealed record GeneratorResult(
        GeneratorDriverRunResult RunResult,
        Compilation OutputCompilation,
        ImmutableArray<Diagnostic> GeneratorDiagnostics);
}
