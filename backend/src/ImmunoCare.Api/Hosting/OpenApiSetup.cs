using System.Collections;
using System.Reflection;
using System.Text.Json;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// The API description the frontend's types are generated from (platform-hardening.md, 2.4). Three corrections to the
/// default description. They change only the description, never what the API accepts or sends:
/// <list type="bullet">
/// <item>Numbers are described as numbers. ASP.NET Core also <i>accepts</i> numbers written as strings, and describes
/// every integer and decimal as "number or string"; the API always <i>sends</i> numbers, so the generated types would be
/// needlessly loose (an id typed <c>number | string</c>).</item>
/// <item>The tab sections' payloads are described. A section's <c>data</c> is an <c>object</c> (one of several shapes,
/// chosen by <c>type</c>), so the default description has no schema for any of them. Every public <c>*Section</c>
/// record in the Application layer is added to the components, so a change to a payload shows in the description and
/// fails the drift check like any other change.</item>
/// <item>Those payloads keep their nullable records: see <see cref="MarkNullableReferences"/>.</item>
/// </list>
/// </summary>
public static class OpenApiSetup
{
    /// <summary>
    /// Where the description is served (anonymously): Development, for developers, and Testing, for the drift check.
    /// Never in staging or production, where it would describe every endpoint to anyone.
    /// </summary>
    public static bool IsMapped(IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment("Testing");

    public static IServiceCollection AddImmunoCareOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.AddSchemaTransformer((schema, _, _) =>
            {
                DescribeNumbersAsNumbers(schema);
                return Task.CompletedTask;
            });
            options.AddDocumentTransformer(async (document, context, cancellationToken) =>
            {
                document.Components ??= new OpenApiComponents();
                document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
                foreach (var payload in SectionPayloadTypes())
                {
                    if (!document.Components.Schemas.ContainsKey(payload.Name))
                    {
                        var schema = await context.GetOrCreateSchemaAsync(payload, null, cancellationToken);
                        MarkNullableReferences(payload, schema);
                        document.Components.Schemas[payload.Name] = schema;
                    }
                }
            });
        });

    /// <summary>
    /// The tab sections' payload records: public, named <c>*Section</c>, and not a section wrapper itself (a wrapper has
    /// the untyped <c>Data</c>). Sorted by name, so the description's order never depends on reflection.
    /// </summary>
    public static IReadOnlyList<Type> SectionPayloadTypes() =>
        typeof(SlaTabView).Assembly.GetExportedTypes()
            .Where(type => type.IsClass && type.Name.EndsWith("Section", StringComparison.Ordinal))
            .Where(type => type.GetProperty("Data", BindingFlags.Public | BindingFlags.Instance)?.PropertyType != typeof(object))
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// A schema made outside an endpoint inlines its nested records and drops their nullability: <c>MoneyView? Actual</c>
    /// becomes a plain object. This restores <c>null</c> from the C# annotations, for each property and, recursively,
    /// for the records and lists inside it. (Schemas reached through endpoints already get it right.)
    /// </summary>
    private static void MarkNullableReferences(Type type, IOpenApiSchema schema)
    {
        if (schema is not OpenApiSchema { Properties: { } properties })
        {
            return;
        }

        var nullability = new NullabilityInfoContext();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!properties.TryGetValue(JsonNamingPolicy.CamelCase.ConvertName(property.Name), out var propertySchema))
            {
                continue;
            }

            if (!property.PropertyType.IsValueType && nullability.Create(property).ReadState == NullabilityState.Nullable)
            {
                propertySchema = AllowNull(propertySchema);
                properties[JsonNamingPolicy.CamelCase.ConvertName(property.Name)] = propertySchema;
            }

            MarkNested(property.PropertyType, propertySchema);
        }
    }

    private static void MarkNested(Type type, IOpenApiSchema schema)
    {
        if (type == typeof(string) || type.IsValueType || schema is not OpenApiSchema inline)
        {
            return;
        }

        var element = type.IsArray ? type.GetElementType()
            : type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type) ? type.GetGenericArguments()[^1]
            : null;
        if (element is not null)
        {
            if (inline.Items is { } items)
            {
                MarkNested(element, items);
            }

            return;
        }

        MarkNullableReferences(type, inline);
    }

    private static IOpenApiSchema AllowNull(IOpenApiSchema schema)
    {
        switch (schema)
        {
            case OpenApiSchema inline when inline.Type is { } type:
                inline.Type = type | JsonSchemaType.Null;
                return inline;
            case OpenApiSchemaReference reference:
                return new OpenApiSchema { OneOf = [new OpenApiSchema { Type = JsonSchemaType.Null }, reference] };
            default:
                return schema;
        }
    }

    private static void DescribeNumbersAsNumbers(OpenApiSchema schema)
    {
        if (schema.Type is not { } type
            || (type & (JsonSchemaType.Integer | JsonSchemaType.Number)) == 0
            || (type & JsonSchemaType.String) == 0)
        {
            return;
        }

        schema.Type = type & ~JsonSchemaType.String;
        // The pattern only describes the string form.
        schema.Pattern = null;
    }
}
