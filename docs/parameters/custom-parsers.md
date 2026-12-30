# Custom parsing with `IArgumentParser<T>`

For types with no built-in support, implement `IArgumentParser<T>` and annotate the parameter with `[ArgumentParser]`.

## Implementing a parser

```csharp
public class SemVerParser : IArgumentParser<SemVer>
{
    public bool TryParse(string value, ParserOptions options, out SemVer result) =>
        SemVer.TryParse(value, out result);
}
```

`options` holds the app's [culture and styles](index.md#culture-and-styles). Pass them on when you parse numbers or dates, so your type parses the same way as the built-in ones.

:::{important}
`IArgumentParser<T>.TryParse` used to be `bool TryParse(string raw, out T value)`. It now takes the options too, so a parser written for an earlier version no longer compiles. Add the parameter between the two, and use it where you parse a number or a date:

```csharp
// before
public bool TryParse(string raw, out Port value) { var ok = int.TryParse(raw, out var n); … }
// after
public bool TryParse(string raw, ParserOptions options, out Port value) { var ok = int.TryParse(raw, options.NumberStyles, options.Culture, out var n); … }
```
:::

## Using the parser

Annotate the parameter with `[ArgumentParser(typeof(...))]`:

```csharp
public static Task<int> Release([ArgumentParser(typeof(SemVerParser))] SemVer version) { … }
// myapp release 1.2.3
```

A parser for a struct `T` also binds `T?`, which is `null` when the option is absent. If the parser implements `IArgumentParser<T?>` too, that one is used.

## Types that implement `IParsable<T>`

They [bind without a parser](index.md#iparsablet-types). Use an `[ArgumentParser]` to accept another format than the type's own.

## Package reference

`IArgumentParser<T>` is defined in `Nullean.Argh.Interfaces`.

:::{tip}
If you are building a shared library of custom parsers for reuse across multiple CLI apps, reference the interfaces package directly:

```xml
<ItemGroup>
  <PackageReference Include="Nullean.Argh.Interfaces" />
</ItemGroup>
```

For normal apps that reference `Nullean.Argh` or `Nullean.Argh.Hosting`, the interfaces are already available transitively.
:::
