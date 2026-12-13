# 15 - Option sources

> Source code: [examples/15-OptionSources](https://github.com/mauve/Mauve.Cli/tree/adfb5909c815ebdc12627ac084beae1338d1dde7/examples/15-OptionSources)

Both applications print where each option value came from. `--mode` uses its
declared default, `--region` reads `SOURCE_REGION`, and required `--profile`
must be supplied on the command line. The output shows each option's
`ValueOrigin` without printing its value.

```sh
SOURCE_REGION=west dotnet run --project examples/15-OptionSources/Declarative -- --profile local
SOURCE_REGION=west dotnet run --project examples/15-OptionSources/Manual -- --profile local
```

Both forms print:

```text
--mode: Default
--region: Environment
--profile: Explicit
```
