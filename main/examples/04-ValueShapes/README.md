# 04 - Value shapes

> Source code: [examples/04-ValueShapes](https://github.com/mauve/Mauve.Cli/tree/0f9824e02c8b5cdfe36ef2b72360d5bfff4fd063/examples/04-ValueShapes)

Both projects show a boolean flag, an optional nullable scalar, a collection
built from repeated `--tag` occurrences, and a final rest positional. Bare
`--filter` selects its declared null value without consuming the next token;
`--filter=recent` supplies an explicit value.

```sh
dotnet run --project examples/04-ValueShapes/Declarative -- inspect --tag alpha --filter source.txt
dotnet run --project examples/04-ValueShapes/Declarative -- inspect --tag alpha --filter=recent source.txt
dotnet run --project examples/04-ValueShapes/Manual -- inspect --tag alpha --filter source.txt
dotnet run --project examples/04-ValueShapes/Manual -- inspect --tag alpha --filter=recent source.txt
```
