# Steadyprint for .NET

The .NET client for [Steadyprint](https://steadyprint.eu), an API that turns HTML into PDF: ordinary PDF,
PDF/A for archives, PDF/UA for accessibility, and Factur-X, ZUGFeRD and XRechnung e-invoices. It has no
dependencies.

**Not on NuGet yet.** When it is, this installs it:

```
dotnet add package Steadyprint
```

You need a key from the [developer portal](https://developers.steadyprint.eu). Keep it on a server: whoever has it
uses your plan.

## HTML to PDF

.NET 8 or newer.

```csharp
using Steadyprint;

var steadyprint = new SteadyprintClient(Environment.GetEnvironmentVariable("STEADYPRINT_KEY")!);

var result = await steadyprint.RenderAsync("<h1>Hello</h1>", variant: "a-2b");
await File.WriteAllBytesAsync("hello.pdf", result.Pdf);
```

## An e-invoice: Factur-X, ZUGFeRD or XRechnung

```csharp
var result = await steadyprint.RenderInvoiceAsync(html, await File.ReadAllBytesAsync("factur-x.xml"), profile: "en16931");
```

## An accessible PDF

```csharp
var result = await steadyprint.RenderAsync(html, variant: "ua-1");
Console.WriteLine(result.Accessibility!.Verdict);      // passed, check or failed
foreach (var finding in result.Accessibility.Findings)
    Console.WriteLine($"{finding.Check} {finding.Count}");   // alt 3
```

With `strict: true`, a document that lacks what PDF/UA requires is an exception and not a PDF:

```csharp
try
{
    await steadyprint.RenderAsync(html, variant: "ua-1", strict: true);
}
catch (SteadyprintException failure)
{
    Console.WriteLine(failure.Message);
}
```


## Good to know

- Images, fonts and styles must be inside the HTML. The service fetches nothing.
- `variant` is a PDF/A or PDF/UA standard, such as `a-2b` or `ua-1`; `version` is for an ordinary PDF. Use one of them.
- The XML of an invoice is carried as it is, and not checked. Its profile is `en16931` unless you name another.
- A 429 or 503 is sent again, twice unless you say otherwise. Bring an `HttpClient` of your own to set its timeout or to use `IHttpClientFactory`.

[Getting started](https://steadyprint.eu/getting-started/) · [E-invoices](https://steadyprint.eu/factur-x-zugferd/) ·
[Accessible PDF](https://steadyprint.eu/accessible-pdf/)

## Licence

[MIT](LICENSE)
