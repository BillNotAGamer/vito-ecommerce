using Microsoft.AspNetCore.Http;

namespace VitoEShop.API.Extensions;

public static class ImageUrlHelper
{
    public static string ResolveImageUrl(HttpRequest request, string? storedUrl)
    {
        if (string.IsNullOrWhiteSpace(storedUrl))
        {
            return string.Empty;
        }

        if (storedUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            return storedUrl;
        }

        var normalized = storedUrl.StartsWith("/")
            ? storedUrl
            : $"/{storedUrl}".Replace("\\", "/");

        var baseUrl = $"{request.Scheme}://{request.Host}";
        return $"{baseUrl}{normalized}";
    }
}
