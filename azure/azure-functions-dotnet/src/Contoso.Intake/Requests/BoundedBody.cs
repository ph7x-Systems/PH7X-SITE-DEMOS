using Microsoft.AspNetCore.Http;

namespace Contoso.Intake.Requests;

internal static class BoundedBody
{
    /// <summary>
    /// Reads the body up to <paramref name="limit"/> bytes. Returns null when the body is
    /// larger, whether or not the client declared a Content-Length.
    /// </summary>
    public static async Task<ReadOnlyMemory<byte>?> ReadAsync(HttpRequest request, int limit, CancellationToken cancellationToken)
    {
        if (request.ContentLength > limit)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
