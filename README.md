# zugferd-dotnet

C# library for reading and writing ZUGFeRD, Factur-X and XRechnung invoice XML. Companion projects extract and embed invoice XML in PDFs, export invoice data to Excel, and render invoices as HTML.

> **Renamed, formerly FacturX-csharp.** Version 2.0.0 is a breaking rename. The NuGet packages are now `ZeugIT.ZUGFeRD` and `ZeugIT.ZUGFeRD.PDF` (formerly `FacturX-csharp` and `FacturX.PDF-csharp`). Namespaces and assemblies are `ZUGFeRD`, `ZUGFeRD.PDF`, `ZUGFeRD.Excel` and `ZUGFeRD.Render`. `FacturXVersion` is now `ZUGFeRDVersion` and `FacturXFormats` is now `ZUGFeRDFormats`. The assemblies are signed with new strong-name keys. To upgrade, switch the package, replace `using FacturX` with `using ZUGFeRD` and rename the two types. The format names Factur-X and `factur-x.xml` are unchanged.

## Format support

| Format | Read | Write |
| --- | --- | --- |
| ZUGFeRD 1.0 | Basic, Comfort, Extended | Same profiles via `Version1` |
| ZUGFeRD 2.0 | Minimum, Basic WL, Basic, EN 16931, Extended | Same profile selections via `Version20`. The tested scenarios validate against the bundled 2.0 and 2.0.1 XSDs. |
| ZUGFeRD 2.1/2.1.1, 2.2, 2.3 and Factur-X 1.0.x | Samples of the five shared profiles read via a common CII reader | `Version23` writes the shared CII form for Minimum, Basic WL, Basic, EN 16931 and Extended. The API has no patch-version selector. |
| XRechnung CII | Recognizes guideline IDs for 1.2, 2.0–2.3 and 3.0. The 3.0 extension can return `Profile.Unknown`. | `Version23` with `XRechnung1` emits the 1.2 ID. With `XRechnung`, it emits the 3.0 ID on current dates. |
| UBL | Invoice and CreditNote input, with partial field coverage. The profile comes from `cbc:CustomizationID`: XRechnung IDs give `Profile.XRechnung`, the Peppol BIS ID gives `Profile.Comfort`, other IDs give `Profile.Unknown`. | Use `Version23`, `Profile.XRechnung` and `ZUGFeRDFormats.UBL`. |

For ZUGFeRD 2.x and Factur-X, choose `Profile.Comfort` for EN 16931. Minimum and Basic WL are header-level profiles. The EReporting reader recognizes a dedicated ID. Saving with `Profile.EReporting` throws `UnsupportedException`.

Selected ZUGFeRD 2.4 / Factur-X 1.08 samples also load through the shared reader. The library has no dedicated writer for that release.

A successful read or write can still lose fields or produce invalid output. Check production XML against the target schema and business rules. In particular, the PDF output needs independent PDF/A validation. The [audit backlog](https://github.com/zeug-it/zugferd-dotnet/issues/77) tracks known problems.

## Installation

Install the XML library from NuGet.

```bash
dotnet add package ZeugIT.ZUGFeRD --prerelease
```

For PDF support, reference the [PDF project](ZUGFeRD.PDF/ZUGFeRD.PDF.csproj) from a source copy.

```bash
dotnet add reference /path/to/zugferd-dotnet/ZUGFeRD.PDF/ZUGFeRD.PDF.csproj
```

The PDF project's package ID is `ZeugIT.ZUGFeRD.PDF`. Use the source reference because this ID has no published version on nuget.org.

## Create and save invoice XML

Use `Version1` for legacy ZUGFeRD 1.0 or `Version23` for the shared ZUGFeRD 2.3 / Factur-X CII form. File names here identify the XML outputs on disk.

```csharp
using System;
using ZUGFeRD;

var date = new DateTime(2026, 11, 4);
var invoice = InvoiceDescriptor.CreateInvoice("INV-001", date, CurrencyCodes.EUR);
invoice.SetSeller("Example Seller", "10115", "Berlin", "Example Street 1", CountryCodes.DE);
invoice.SetBuyer("Example Buyer", "10117", "Berlin", "Example Street 2", CountryCodes.DE);
invoice.AddSellerTaxRegistration("DE123456789", TaxRegistrationSchemeID.VA);
invoice.ActualDeliveryDate = date;
invoice.AddTradePaymentTerms("Pay within 30 days", date.AddDays(30));
invoice.AddTradeLineItem("Service", 100m, QuantityCodes.C62, billedQuantity: 1m,
    lineTotalAmount: 100m, taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m);
invoice.AddApplicableTradeTax(100m, 19m, 19m, TaxTypes.VAT, TaxCategoryCodes.S);
invoice.SetTotals(100m, taxBasisAmount: 100m, taxTotalAmount: 19m,
    grandTotalAmount: 119m, duePayableAmount: 119m);

invoice.Save("zugferd-1.xml", ZUGFeRDVersion.Version1, Profile.Comfort);
invoice.Save("factur-x.xml", ZUGFeRDVersion.Version23, Profile.Comfort);

var fromXml = InvoiceDescriptor.Load("factur-x.xml");
Console.WriteLine($"{fromXml.InvoiceNo} | {fromXml.Profile} | {fromXml.GrandTotalAmount} {fromXml.Currency}");
```

## Embed and read invoice XML in a PDF

Add `using ZUGFeRD.PDF;` with the imports above. Continue with the same invoice and supply `visual-invoice.pdf` containing its human-readable representation. The saver imports the source pages and attaches `factur-x.xml`. For ZUGFeRD 1.0, select `Version1` to attach `ZUGFeRD-invoice.xml`.

```csharp
InvoicePdfProcessor.SaveToPdf("hybrid-invoice.pdf", ZUGFeRDVersion.Version23,
    Profile.Comfort, ZUGFeRDFormats.CII, "visual-invoice.pdf", invoice);

var fromPdf = InvoicePdfProcessor.LoadFromPdf("hybrid-invoice.pdf");
Console.WriteLine($"{fromPdf.InvoiceNo} | {fromPdf.Profile} | {fromPdf.GrandTotalAmount} {fromPdf.Currency}");
```

## Repository layout and development

| Project | Purpose |
| --- | --- |
| [ZUGFeRD](ZUGFeRD/) | Invoice model, XML readers and writers |
| [ZUGFeRD.PDF](ZUGFeRD.PDF/) | Extract and embed invoice XML |
| [ZUGFeRD.Excel](ZUGFeRD.Excel/) | Export invoice data to Excel |
| [ZUGFeRD.Render](ZUGFeRD.Render/) | Render invoices as HTML |
| [ZUGFeRD.Test](ZUGFeRD.Test/), [ZUGFeRD.PDF.Test](ZUGFeRD.PDF.Test/), [ZUGFeRD.Render.Test](ZUGFeRD.Render.Test/) | Automated tests |
| [ZUGFeRD.Excel.Test](ZUGFeRD.Excel.Test/), [ZUGFeRD.Render.Demo](ZUGFeRD.Render.Demo/) | Excel export and HTML rendering demos |

Build with the .NET 10 SDK. The two test projects below target .NET 8. When only the .NET 10 runtime is installed, set `DOTNET_ROLL_FORWARD=Major` for the test commands.

```bash
dotnet build zugferd-dotnet.slnx
dotnet test ZUGFeRD.Test/ZUGFeRD.Test.csproj
dotnet test ZUGFeRD.PDF.Test/ZUGFeRD.PDF.Test.csproj
```

For bug reports and contributions, start with the [issue tracker](https://github.com/zeug-it/zugferd-dotnet/issues). Include the version and profile, a minimal sample you can share, and any validator errors. Use the [pull request template](.github/pull_request_template.md) for patches.

## Licence and attribution

The strong-name key files (`*.snk`) are committed on purpose, as usual for open-source .NET libraries: strong naming gives the assemblies a stable identity and is not a security feature, so anyone can build compatible assemblies.

The library source is licensed under [Apache-2.0](LICENSE.txt). Stephan Stapel / STwo Industries GmbH created [ZUGFeRD-csharp](https://github.com/stephanstapel/ZUGFeRD-csharp). This fork descends from Hervé Cadroy's fork of that project. The rights holder for changes in this fork is zeug.it.

The `ZUGFeRD.Excel` project depends on EPPlus 7.5.0. EPPlus uses the Polyform Noncommercial licence for noncommercial use and offers a separate commercial licence. The maintainer plans to replace EPPlus. [EPPlus licensing](https://epplussoftware.com/en/Home/LgplToPolyform)

## Standards and sources

- FeRD confirms that ZUGFeRD 2.3.3 and Factur-X 1.07.3 are technically identical. The joint release defines the profiles and packages the specification, XSDs, rules and examples. The specification covers the hybrid PDF/A-3 embedding rules. [FeRD release](https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-233-english) · [FeRD version archive](https://www.ferd-net.de/en/standards/zugferd/factur-x/zugferd-version-archive) · [FNFE-MPE specification and downloads](https://fnfe-mpe.org/factur-x/factur-x_en/) · [Joint release notes](https://fnfe-mpe.org/wp-content/uploads/2025/05/Press-Release_Factur-X-1.07.3_Zugferd-2.3.3-EN-VF.pdf)
- EN 16931-1:2017 defines the core semantic model. The corresponding syntax bindings use UN/CEFACT CII D16B and OASIS UBL 2.1. The joint 2.3.3 release describes its move to CII D22B with D16B backward compatibility. [European Commission standard overview](https://ec.europa.eu/digital-building-blocks/sites/spaces/DIGITAL/pages/467108931/Navigating%2Bthe%2BeInvoicing%2Bstandard%2Bdocumentation) · [Syntax bindings](https://ec.europa.eu/digital-building-blocks/sites/spaces/DIGITAL/pages/467108934/Required%2Bsyntaxes) · [OASIS UBL 2.1 specification and schemas](https://docs.oasis-open.org/ubl/os-UBL-2.1/UBL-2.1.html)
- KoSIT publishes XRechnung specifications and validation artefacts. [XRechnung versions and bundles](https://xeinkauf.de/xrechnung/versionen-und-bundles/) · [Validator](https://github.com/itplr-kosit/validator) · [Validator configuration](https://github.com/itplr-kosit/validator-configuration-xrechnung/releases) · [Schematron rules](https://github.com/itplr-kosit/xrechnung-schematron)
- ISO 19005-3 defines PDF/A-3 and its support for embedded files based on PDF 1.7. [ISO 19005-3](https://committee.iso.org/standard/57229.html) · [ISO 32000-1](https://committee.iso.org/standard/51502.html)

The [bundled reference material](documentation/) is large and may move out of the repository. It includes these specification and schema collections.

| Versions | Copies in this repository |
| --- | --- |
| ZUGFeRD 1.0, 2.0 and 2.0.1 | [1.0](documentation/zugferd10/), [2.0](documentation/zugferd20/), [2.0.1](documentation/zugferdi201/) |
| ZUGFeRD 2.1, 2.1.1 and 2.2 | [2.1 DE](documentation/zugferd21de/), [2.1.1 DE](documentation/zugferd211de/), [2.1.1 EN](documentation/zugferd211en/), [2.2 / Factur-X 1.0.06](documentation/zugferd22de/) |
| ZUGFeRD 2.3 series, 2.4 and 2.5.2 | [2.3 DE](documentation/zugferd23de/), [2.3 EN](documentation/zugferd23en/) (2.3/2.3.2 and Factur-X 1.0.07/1.07.2 material), [2.3.3 / 1.07.3](documentation/zugferd233de/), [2.4 / 1.08 DE](documentation/zugferd240de/), [2.4 / 1.08 EN](documentation/zugferd240en/), [2.5.2 / 1.09.2 DE](documentation/zugferd252de/) |
| XRechnung | [1.2, 2.0.0, 2.1.1, 2.2.0, 2.3.1 and 3.0.1](documentation/xRechnung/) |
