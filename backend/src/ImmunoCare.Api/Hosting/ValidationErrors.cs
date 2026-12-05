using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// Makes every automatic 400 name fields the way the JSON does, so a form can put each error next to its field:
/// <list type="bullet">
/// <item>Validation attributes report the camelCase JSON name ("isActive", not "IsActive"; "roleIds[0]").</item>
/// <item>A value that isn't valid JSON for its field ("$.targetCompletionDate") is reported under the field's name
/// ("targetCompletionDate"), with a plain message instead of the serializer's text.</item>
/// </list>
/// (MVC's SystemTextJsonValidationMetadataProvider does not rename errors of record constructor parameters, which
/// is how ImmunoCare's request bodies are written, so the keys are renamed here.)
/// </summary>
internal static class ValidationErrors
{
    public const string NotValid = "This value is not valid.";
    public const string UnreadableBody = "The request body is not valid JSON.";

    /// <summary>The key for the whole body when it can't be read at all.</summary>
    public const string BodyKey = "$";

    public static IMvcBuilder UseJsonNamesInValidationErrors(this IMvcBuilder mvc) =>
        mvc.ConfigureApiBehaviorOptions(options =>
        {
            var standard = options.InvalidModelStateResponseFactory;
            options.InvalidModelStateResponseFactory = context =>
            {
                Rename(context.ModelState);
                return standard(context);
            };
        });

    /// <summary>Moves each error to its JSON field name; "$.field…" errors also get a plain message.</summary>
    internal static void Rename(ModelStateDictionary modelState)
    {
        var withErrors = modelState.Where(e => e.Value is { Errors.Count: > 0 })
            .Select(e => (e.Key, Messages: e.Value!.Errors.Select(x => x.ErrorMessage).ToList()))
            .ToList();
        modelState.Clear();
        foreach (var (key, messages) in withErrors)
        {
            if (key.StartsWith('$'))
            {
                var field = FieldOf(key);
                if (modelState[field] is not { Errors.Count: > 0 })
                {
                    modelState.AddModelError(field, field == BodyKey ? UnreadableBody : NotValid);
                }

                continue;
            }

            var name = CamelCase(key);
            foreach (var message in messages)
            {
                modelState.AddModelError(name, message);
            }
        }
    }

    /// <summary>"$.targetCompletionDate" → "targetCompletionDate"; "$.items[2].id" → "items"; "$" → "$".</summary>
    internal static string FieldOf(string jsonPath)
    {
        if (!jsonPath.StartsWith("$.", StringComparison.Ordinal))
        {
            return BodyKey;
        }

        var rest = jsonPath[2..];
        var end = rest.IndexOfAny(['.', '[']);
        var field = end < 0 ? rest : rest[..end];
        return field.Length == 0 ? BodyKey : field;
    }

    /// <summary>"RoleIds[0]" → "roleIds[0]"; "Address.PostCode" → "address.postCode"; "limit" stays.</summary>
    internal static string CamelCase(string key) =>
        string.Join('.', key.Split('.').Select(segment =>
        {
            var bracket = segment.IndexOf('[');
            var name = bracket < 0 ? segment : segment[..bracket];
            return JsonNamingPolicy.CamelCase.ConvertName(name) + (bracket < 0 ? "" : segment[bracket..]);
        }));
}
