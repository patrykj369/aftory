// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Aftory.Infrastructure.Products;

/// <summary>
/// CycloneDX XML (FR-014) validated against the official XSDs pinned in
/// contracts/schemas/vendor/cyclonedx. No DTD, no external entity and no schema is ever fetched:
/// the XSD's import of the SPDX licence schema resolves to the local copy.
/// </summary>
public sealed class CycloneDxXmlValidator
{
    private const string BomNamespacePrefix = "http://cyclonedx.org/schema/bom/";
    private const string SpdxNamespace = "http://cyclonedx.org/schema/spdx";

    private readonly ConcurrentDictionary<string, Lazy<XmlSchemaSet>> _schemas = new();
    private readonly string _schemaRoot;

    public CycloneDxXmlValidator(string? schemaRoot = null) =>
        _schemaRoot = schemaRoot ?? Path.Combine(AppContext.BaseDirectory, "schemas", "cyclonedx");

    public static IReadOnlyList<SbomIssue> Precheck(ReadOnlyMemory<byte> document)
    {
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(document.ToArray(), writable: false), Safe());
            reader.MoveToContent();
            return Header(reader.LocalName, reader.NamespaceURI, out _);
        }
        catch (XmlException ex)
        {
            return [Issue(ex.LineNumber, ex.LinePosition, "Not a well-formed XML document (DTDs are not allowed).")];
        }
    }

    public SbomAnalysis Analyze(ReadOnlyMemory<byte> document)
    {
        var precheck = Precheck(document);
        if (precheck.Count > 0)
        {
            return CycloneDxValidator.Rejected([.. precheck]);
        }

        string version;
        using (var probe = XmlReader.Create(new MemoryStream(document.ToArray(), writable: false), Safe()))
        {
            probe.MoveToContent();
            Header(probe.LocalName, probe.NamespaceURI, out version!);
        }

        var issues = new List<SbomIssue>();
        var settings = Safe();
        settings.ValidationType = ValidationType.Schema;
        settings.Schemas = _schemas.GetOrAdd(version, v => new Lazy<XmlSchemaSet>(() => Load(v))).Value;
        settings.ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings;
        settings.ValidationEventHandler += (_, e) =>
        {
            if (issues.Count < CycloneDxValidator.MaxIssues)
            {
                issues.Add(Issue(e.Exception.LineNumber, e.Exception.LinePosition, e.Message));
            }
        };

        XDocument xml;
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(document.ToArray(), writable: false), settings);
            xml = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            return CycloneDxValidator.Rejected(Issue(ex.LineNumber, ex.LinePosition, "Not a well-formed XML document."));
        }

        if (issues.Count > 0)
        {
            return CycloneDxValidator.Rejected([.. issues]);
        }

        XNamespace ns = BomNamespacePrefix + version;
        var root = xml.Root!;
        var components = new List<SbomComponentInfo>();
        if (!Flatten(root.Element(ns + "components"), ns, components))
        {
            return CycloneDxValidator.Rejected(new SbomIssue("components", $"More than {CycloneDxValidator.MaxComponents} components; split the SBOM or raise the limit."));
        }

        var metadata = root.Element(ns + "metadata");
        var subject = metadata?.Element(ns + "component");
        return new SbomAnalysis(
            [],
            version,
            (string?)root.Attribute("serialNumber"),
            int.TryParse((string?)root.Attribute("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var bomVersion) ? bomVersion : null,
            subject?.Element(ns + "name")?.Value,
            subject?.Element(ns + "version")?.Value,
            DateTimeOffset.TryParse(metadata?.Element(ns + "timestamp")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null,
            components);
    }

    private static List<SbomIssue> Header(string localName, string ns, out string? version)
    {
        version = null;
        if (localName != "bom" || !ns.StartsWith(BomNamespacePrefix, StringComparison.Ordinal))
        {
            return [new SbomIssue("$", $"The root element must be <bom> in the CycloneDX namespace {BomNamespacePrefix}<version>.")];
        }

        version = ns[BomNamespacePrefix.Length..];
        return CycloneDxValidator.SupportedVersions.Contains(version)
            ? []
            : [new SbomIssue("specVersion", $"Supported versions: {string.Join(", ", CycloneDxValidator.SupportedVersions)}. Got: {version}.")];
    }

    private static bool Flatten(XElement? list, XNamespace ns, List<SbomComponentInfo> into)
    {
        if (list is null)
        {
            return true;
        }

        foreach (var c in list.Elements(ns + "component"))
        {
            if (into.Count >= CycloneDxValidator.MaxComponents)
            {
                return false;
            }

            into.Add(new SbomComponentInfo((string?)c.Attribute("bom-ref"), (string?)c.Attribute("type") ?? "library",
                c.Element(ns + "group")?.Value, c.Element(ns + "name")?.Value ?? "", c.Element(ns + "version")?.Value, c.Element(ns + "purl")?.Value,
                c.Element(ns + "cpe")?.Value));
            if (!Flatten(c.Element(ns + "components"), ns, into))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>No DTD, no resolver: an SBOM cannot make the server read a file or a URL.</summary>
    private static XmlReaderSettings Safe() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersFromEntities = 0,
        IgnoreComments = true,
    };

    private XmlSchemaSet Load(string version)
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        var directory = Path.Combine(_schemaRoot, version);
        using (var spdx = XmlReader.Create(Path.Combine(directory, "spdx.xsd"), Safe()))
        {
            set.Add(SpdxNamespace, spdx);
        }

        using (var bom = XmlReader.Create(Path.Combine(directory, $"bom-{version}.xsd"), Safe()))
        {
            set.Add(BomNamespacePrefix + version, bom);
        }

        set.Compile();
        return set;
    }

    private static SbomIssue Issue(int line, int column, string message) =>
        new(line > 0 ? string.Create(CultureInfo.InvariantCulture, $"line {line}:{column}") : "$", message);
}
