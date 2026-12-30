# PowerShell module

`myapp __powershell-module` writes a PowerShell module with a function for each command, so PowerShell users get typed parameters, IntelliSense, `Get-Help` and errors. It works in PowerShell 7 and Windows PowerShell 5.1.

```powershell
Invoke-MyappStorageUpload -Path ./build.zip -Retries 3 -NoOverwrite
```

A function only turns its parameters into arguments and runs your app. The app still does the parsing and validation, and applies the defaults.

## Loading the module

Write it once to a folder on `$env:PSModulePath`. PowerShell then loads it when one of its functions is first used:

```powershell
myapp __powershell-module --output "$HOME\Documents\PowerShell\Modules\Myapp"
```

Windows PowerShell 5.1 looks in `Documents\WindowsPowerShell\Modules`. When the installed app has another version than the module, importing the module gives a warning.

Or generate it in your profile, which starts the app with every shell:

```powershell
myapp __powershell-module | Out-String | ForEach-Object { New-Module -Name myapp ([scriptblock]::Create($_)) } | Import-Module
```

## Functions

A function is named `Invoke-{App}{Namespace}{Command}`. Use `[PowerShellVerb]` to choose the name:

```csharp
/// <summary>List the blobs.</summary>
[PowerShellVerb("Get-MyappBlob")]
public static void List() { … }
```

The name must be a verb, a hyphen and a noun of letters and digits, such as `Get-MyappBlob`. Anything else, such as `List`, `Get-` or `Get-App-List`, is a build error (`AGH0044`).

`[Hidden]` commands have no function, and hidden parameters are left out unless they are required. Global and namespace options are parameters of each function that takes them; `$PSDefaultParameterValues` sets one for a whole session.

## Parameters

| C# | PowerShell |
|---|---|
| `bool` | `[switch]`. One that defaults to `true` becomes `-No{Name}`. |
| Numbers | The same type |
| Enums, union cases | `[string]` with `[ValidateSet]` |
| Collections | An array |
| `TimeSpan`, `DateTime`, `DateTimeOffset`, `DateOnly` | `[string]`, or the .NET type with `--strong` |
| Anything else | `[string]` |

- Required parameters are `Mandatory`, and arguments have a `Position`.
- With `--strong`, PowerShell checks dates and durations, but formats of your app such as `5m` no longer work. `DateOnly` stays a `[string]` before PowerShell 7.2.
- A `bool` named `verbose` or `debug` is set by PowerShell's own `-Verbose` or `-Debug`. Another parameter with the name of a PowerShell one gets the suffix `Option`, such as `-ErrorActionOption`.
- An argument that starts with `-` is read as an option, as on the command line.

## Confirmation and errors

- A command with `Intent.Destructive` or `Intent.RequiresConfirmation`, or with a `[DryRun]` flag, supports `-Confirm` and `-WhatIf`. `-WhatIf` passes the `[DryRun]` flag; without one, the app doesn't run. After confirmation the `[ConfirmationSkip]` flag is passed.
- An exit code other than 0 is a terminating error, so scripts stop.
