using System.IO;
using System.Text;
using D365KnowledgeBase.ERParser;

namespace D365ERDiffTool.Diff;

/// <summary>
/// Turns a parsed configuration into the semantic tree the structural diff runs over: the shape
/// the D365 designer shows, not the shape the XML happens to have.
/// </summary>
public static class ErTreeBuilder
{
    public static ErNode Build(ErConfiguration configuration)
    {
        var envelope = configuration.Envelope;

        var root = new ErNode
        {
            Key = "root",
            Kind = "Configuration",
            Caption = envelope.SolutionName ?? Path.GetFileNameWithoutExtension(envelope.FilePath),
            Detail = envelope.Kind.ToDisplayName()
        };

        root.Children.Add(BuildHeader(envelope));

        if (configuration.DataModel is { } model)
            root.Children.Add(BuildDataModel(model));

        if (configuration.Format is { } format)
        {
            root.Children.Add(BuildFormat(format));

            if (format.Mapping is { } formatMapping)
                root.Children.Add(BuildFormatMapping(formatMapping));
        }

        // Mapping lines are read from every file regardless of its declared type — a format or a
        // model can carry lines of its own (schema doc §3) — so they are appended wherever found.
        var mappings = configuration.ModelMapping?.Mappings;
        if (mappings is not null)
            foreach (var mapping in mappings)
                root.Children.Add(BuildMappingLine(mapping));

        return root;
    }

    private static ErNode BuildHeader(ErEnvelope envelope)
    {
        var node = new ErNode
        {
            Key = "header",
            Kind = "Header",
            Caption = "Configuration header",
            Detail = envelope.PublicVersionNumber
        };

        node.Add("Name", envelope.SolutionName);
        node.Add("Description", envelope.SolutionDescription);
        node.Add("Version", envelope.VersionNumber?.ToString());
        node.Add("Public version", envelope.PublicVersionNumber);
        node.Add("Version description", envelope.Description);
        node.Add("Exported", envelope.Timestamp);
        node.Add("Version status", envelope.VersionStatus);
        node.Add("Base", envelope.BaseReference);
        node.Add("Base name", envelope.BaseName);
        node.Add("Countries", envelope.CountryRegionCodes);
        node.Add("Vendor", envelope.VendorName);

        return node;
    }

    // ---------------------------------------------------------------- data model

    private static ErNode BuildDataModel(ErDataModel model)
    {
        var node = new ErNode
        {
            Key = "model",
            Kind = "Data model",
            Caption = model.Name ?? "Data model",
            Detail = model.Descriptors.Count + " descriptors"
        };

        node.Add("Description", model.Description);
        node.Add("Default root", model.DefaultRoot);

        // Descriptors are listed flat and keyed by name rather than expanded into the root trees
        // the designer draws. The model graph can cycle (schema doc §10.9), and a flat listing both
        // sidesteps that and reports a changed descriptor once instead of once per place it is
        // reachable from.
        foreach (var descriptor in model.Descriptors.Values
                     .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            var descriptorNode = new ErNode
            {
                Key = descriptor.Name,
                Kind = "Descriptor",
                Caption = descriptor.Name,
                Detail = descriptor.IsRoot ? "root" : descriptor.IsEnum ? "enum" : null
            };

            descriptorNode.Add("Label", descriptor.Label);
            descriptorNode.Add("Description", descriptor.Description);
            descriptorNode.Add("Is root", descriptor.IsRoot ? "yes" : null);
            descriptorNode.Add("Is enum", descriptor.IsEnum ? "yes" : null);

            foreach (var item in descriptor.Items)
            {
                var itemNode = new ErNode
                {
                    Key = item.Name,
                    Kind = "Field",
                    Caption = item.Name,
                    Detail = item.Type.ToDisplayName()
                };

                itemNode.Add("Type", item.Type == ErDataType.Unknown
                    ? "raw " + item.RawType
                    : item.Type.ToDisplayName());
                itemNode.Add("Type descriptor", item.TypeDescriptor);
                itemNode.Add("Label", item.Label);
                itemNode.Add("Description", item.Description);

                descriptorNode.Children.Add(itemNode);
            }

            node.Children.Add(descriptorNode);
        }

        return node;
    }

    // -------------------------------------------------------------------- format

    private static ErNode BuildFormat(ErFormat format)
    {
        var node = new ErNode
        {
            Key = "format",
            Kind = "Format",
            Caption = format.Name ?? "Format",
            Detail = "component tree"
        };

        node.Add("Description", format.Description);

        if (format.Root is { } componentRoot)
        {
            // Bindings live in the format mapping and point back at components by GUID, so they are
            // resolved here and folded into the component they act on. Left as a separate flat list
            // they would read as several hundred rows keyed by GUID, and a changed expression would
            // never appear next to the element it changes.
            var bindings = format.Mapping?.BindingsByComponent
                           ?? new Dictionary<Guid, List<ErComponentBinding>>();

            node.Children.Add(BuildComponent(componentRoot, bindings, 0));
        }

        return node;
    }

    private static ErNode BuildComponent(
        ErFormatComponent component,
        Dictionary<Guid, List<ErComponentBinding>> bindings,
        int ordinal)
    {
        var caption = component.Name
                      ?? component.ExcelSheetName
                      ?? component.ExcelRange
                      ?? component.Value
                      ?? component.Kind;

        var node = new ErNode
        {
            // A GUID is the stable identity; only the root file component and the odd Excel cell
            // lack one, and position under the parent is enough for those.
            Key = component.Id is { } id
                ? id.ToString("D")
                : component.Kind + "#" + caption + "#" + ordinal,
            Kind = component.Kind,
            Caption = caption,
            Detail = component.Kind
        };

        node.Add("Name", component.Name);
        node.Add("Value", component.Value);
        node.Add("Date format", component.DateFormat);
        node.Add("Encoding", component.Encoding);
        node.Add("Multiplicity", component.Multiplicity);
        node.Add("Transformation", component.Transformation);
        node.Add("Excel range", component.ExcelRange);
        node.Add("Excel sheet", component.ExcelSheetName);
        node.Add("Replication", component.ReplicationDirection);
        node.Add("Delimiter", component.Delimiter);
        node.Add("Maximal length", component.MaximalLength);
        node.Add("Data type", component.DataType);

        if (component.Id is { } componentId && bindings.TryGetValue(componentId, out var list))
        {
            foreach (var binding in list)
            {
                var name = binding.IsValueBinding ? "Bound to" : binding.PropertyName!;
                node.Add(name, binding.Expression);
            }
        }

        var index = 0;
        foreach (var child in component.Children)
            node.Children.Add(BuildComponent(child, bindings, index++));

        return node;
    }

    private static ErNode BuildFormatMapping(ErFormatMappingInfo mapping)
    {
        var node = new ErNode
        {
            Key = "formatmapping",
            Kind = "Format mapping",
            Caption = mapping.Name ?? "Format mapping",
            Detail = mapping.BindingCount + " bindings"
        };

        node.Add("Format version", mapping.FormatVersion);

        foreach (var datasource in mapping.Datasources)
            node.Children.Add(BuildDatasource(datasource));

        return node;
    }

    // ------------------------------------------------------------- model mapping

    private static ErNode BuildMappingLine(ErMappingDefinition mapping)
    {
        var node = new ErNode
        {
            // A mapping file holds several independent lines; the GUID keeps them apart even when
            // two carry the same name.
            Key = mapping.Id ?? mapping.Name,
            Kind = "Mapping line",
            Caption = mapping.Name,
            Detail = mapping.RootDescriptor is { } root
                ? root + " · " + mapping.DirectionName
                : mapping.DirectionName
        };

        // Deriving a configuration reissues the ids of its mapping lines and renames them — D365
        // appends "Copier" or "Copy" — so a parent and its child agree on neither. These are the
        // two things they still agree on.
        //
        // The derivation link first: a derived line records where it came from in @Base, and that
        // reference is the parent line's own id. Declaring both sides of the link under one scheme
        // is what lets a line and its origin recognise each other — and it pairs two siblings as
        // well, since they name the same base.
        node.Identify("derivation", mapping.Id);
        node.Identify("derivation", GuidOf(mapping.BaseReference));

        // Then the model root the line maps, which survives everything but is weaker: it is
        // absent on some lines entirely, and an import and an export line can map the same root,
        // so the direction goes in with it.
        if (mapping.RootDescriptor is { Length: > 0 } descriptor)
            node.Identify("root", descriptor + "|" + mapping.DirectionName);

        node.Add("Name", mapping.Name);
        node.Add("Description", mapping.Description);
        node.Add("Root descriptor", mapping.RootDescriptor);
        node.Add("Model", mapping.ModelName);
        node.Add("Model GUID", mapping.ModelGuid);
        node.Add("Model version", mapping.ModelVersion);
        node.Add("Direction", mapping.DirectionName);
        node.Add("Base", mapping.BaseReference);

        var datasources = new ErNode
        {
            Key = "datasources",
            Kind = "Group",
            Caption = "Data sources",
            Detail = mapping.Datasources.Count + " roots"
        };

        foreach (var datasource in mapping.Datasources)
            datasources.Children.Add(BuildDatasource(datasource));

        node.Children.Add(datasources);

        var bindingGroup = new ErNode
        {
            Key = "bindings",
            Kind = "Group",
            Caption = "Bindings",
            Detail = mapping.Bindings.Count + " bound fields"
        };

        // Sorted by path so the two sides line up even when the export wrote them in a different
        // order; a binding is identified by its model path, not by where it sits in the file.
        foreach (var binding in mapping.Bindings.OrderBy(b => b.Path, StringComparer.OrdinalIgnoreCase))
        {
            var bindingNode = new ErNode
            {
                Key = binding.Path,
                Kind = "Binding",
                Caption = binding.Path
            };

            bindingNode.Add("Expression", binding.Expression);
            bindingGroup.Children.Add(bindingNode);
        }

        node.Children.Add(bindingGroup);

        return node;
    }

    // --------------------------------------------------------------- data source

    private static ErNode BuildDatasource(ErDatasourceNode datasource)
    {
        var node = new ErNode
        {
            Key = datasource.FullPath,
            Kind = datasource.IsSynthetic ? "From model" : "Data source",
            Caption = datasource.Name,
            Detail = Join(datasource.SourceKind, datasource.SourceDetail)
        };

        node.Add("Path", datasource.FullPath);
        node.Add("Kind", datasource.SourceKind);
        node.Add("Detail", datasource.SourceDetail);
        node.Add("Label", datasource.Label);
        node.Add("Help", datasource.Help);
        node.Add("Expression", datasource.Expression);
        node.Add("Model descriptor", datasource.ModelDescriptor);
        node.Add("Model GUID", datasource.ModelGuid);
        node.Add("Model revision", datasource.ModelRevision);
        node.Add("Format GUID", datasource.FormatGuid);

        if (datasource.GroupBy is { } groupBy)
        {
            node.Add("Group list", groupBy.ListToGroup);
            node.Add("Grouped by", string.Join(", ", groupBy.GroupedFields));

            // Aggregations are addressed by name, not by the field they aggregate (schema doc §8),
            // so the name has to travel with the field for the comparison to mean anything.
            var aggregations = new StringBuilder();
            foreach (var aggregation in groupBy.Aggregations)
            {
                if (aggregations.Length > 0) aggregations.Append(", ");

                aggregations.Append(aggregation.Name ?? "(unnamed)")
                            .Append(" = ")
                            .Append(aggregation.Kind.ToDisplayName())
                            .Append('(')
                            .Append(aggregation.FieldPath)
                            .Append(')');
            }

            node.Add("Aggregations", aggregations.Length == 0 ? null : aggregations.ToString());
        }

        foreach (var child in datasource.Children)
            node.Children.Add(BuildDatasource(child));

        return node;
    }

    private static string? Join(params string?[] parts)
    {
        var text = string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));
        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// The object id out of a versioned reference: <c>{guid},97</c> gives <c>{guid}</c>.
    /// <para>
    /// The version is dropped on purpose. A child names the exact parent version it was derived
    /// from, and that version moves on; the object it points at does not.
    /// </para>
    /// </summary>
    private static string? GuidOf(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;

        var comma = reference.IndexOf(',');
        var guid = comma < 0 ? reference : reference[..comma];

        return guid.Length == 0 ? null : guid;
    }
}
