using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// Answers 400 instead of 500 when the text sent holds a character PostgreSQL can't store or compare (the null
/// character, U+0000), in a search box or a form field alike. It never comes from ordinary typing, only from a paste
/// or a crafted request, so it isn't checked field by field.
/// </summary>
internal sealed class UnstorableTextHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public const string Detail = "The text has a character that can't be used. Remove it and try again.";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!IsUnstorableText(exception))
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = "Text not valid", Detail = Detail },
        });
    }

    /// <summary>22021: a text value; 22P05: the same character inside a JSON value. EF Core wraps it when saving.</summary>
    internal static bool IsUnstorableText(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is PostgresException { SqlState: PostgresErrorCodes.CharacterNotInRepertoire or PostgresErrorCodes.UntranslatableCharacter })
            {
                return true;
            }
        }

        return false;
    }
}
