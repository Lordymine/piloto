// fetch: reads an http(s) address and gives its text back to the model.
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>fetch</c>: GET of a public http(s) URL, with the readable text as the result. Not reviewed and not mutating: it
/// changes nothing on the desktop and takes no input. Private and loopback addresses are refused (the app must not be
/// turned into a proxy for local services).
/// </summary>
internal sealed class FetchHandler : StepHandler
{
    /// <summary>The most text returned to the model and the most body read from the server.</summary>
    internal const int MaxChars = 20000, MaxBytes = 2 * 1024 * 1024;
    /// <summary>The request timeout, in seconds.</summary>
    internal const int TimeoutSeconds = 20;
    /// <summary>The HTTP sender (tests replace it); no redirect is followed, so the validated host is the one reached.</summary>
    internal static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Send = DefaultSend;
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false,
        UseProxy = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <inheritdoc/>
    internal override string Action => "fetch";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    static Task<HttpResponseMessage> DefaultSend(HttpRequestMessage request, CancellationToken ct) =>
        Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

    /// <summary>The URL of the step: absolute http(s), anything else is "Fetch needs an http(s) URL".</summary>
    internal static Uri Parse(string? text, string name = "Fetch") =>
        Uri.TryCreate(text, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            ? url : throw new InvalidDataException(name + " needs an http(s) URL");

    /// <summary>Whether the address is private, loopback, link-local or multicast (never fetched).</summary>
    internal static async Task<bool> Private(Uri url, CancellationToken ct)
    {
        if (IPAddress.TryParse(url.Host, out var literal)) return Local(literal);
        try { return (await Dns.GetHostAddressesAsync(url.Host, ct)).Any(Local); }
        // A name that does not resolve fails in the request itself, with its own message.
        catch (Exception e) when (e is System.Net.Sockets.SocketException or ArgumentException) { return false; }
    }

    static bool Local(IPAddress ip) => ip.IsIPv4MappedToIPv6 ? Local(ip.MapToIPv4()) : ip.AddressFamily switch
    {
        System.Net.Sockets.AddressFamily.InterNetworkV6 => ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast
            || IPAddress.IPv6Loopback.Equals(ip) || IPAddress.IPv6Any.Equals(ip),
        _ => IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..]
            or [192, 168, ..] or [169, 254, ..] or [>= 224, ..],
    };

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var url = Parse(step.text);
        // The batch's stop and the request timeout both cancel the read.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        using var response = await Get(url, limit.Token);
        context.Append(Answer((int)response.StatusCode, response.Content.Headers.ContentType?.MediaType ?? "",
            await Limited(response.Content, limit.Token), response.Headers.Location?.ToString()));
        return true;
    }

    /// <summary>The most redirects followed.</summary>
    internal const int MaxRedirects = 5;

    /// <summary>GET of the address, following up to <see cref="MaxRedirects"/> redirects; every hop is checked like the first.</summary>
    internal static async Task<HttpResponseMessage> Get(Uri url, CancellationToken ct)
    {
        for (int hop = 0; ; hop++)
        {
            if (await Private(url, ct)) throw new InvalidDataException("Fetch only reaches public addresses");
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "Piloto");
            var response = await Send(request, ct);
            if (Next(url, response.StatusCode, response.Headers.Location, hop) is not Uri next) return response;
            response.Dispose();
            url = next;
        }
    }

    /// <summary>The next address of a redirect (absolute or relative), or null when the response is final or the limit is reached.</summary>
    internal static Uri? Next(Uri current, HttpStatusCode status, Uri? location, int hop) =>
        hop < MaxRedirects && location != null
        && status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect
            ? location.IsAbsoluteUri ? location : new Uri(current, location) : null;

    /// <summary>The text shown to the model: status (media type, redirect) and the readable body, cut at <see cref="MaxChars"/>.</summary>
    internal static string Answer(int status, string mediaType, string body, string? location = null)
    {
        var text = Readable(body, mediaType);
        if (text.Length > MaxChars) text = text[..MaxChars] + "…";
        return $"HTTP {status}{(mediaType.Length > 0 ? " " + mediaType : "")}{(location != null ? " -> " + location : "")}. " + text;
    }

    // At most MaxBytes of the body, decoded as UTF-8.
    internal static async Task<string> Limited(HttpContent content, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        var buffer = new byte[MaxBytes];
        int read = 0, n;
        while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), ct)) > 0) read += n;
        var bytes = buffer.AsSpan(0, read);
        // A UTF-8 BOM is not text.
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        return Charset(content.Headers.ContentType?.CharSet).GetString(bytes);
    }

    // The declared charset when .NET knows it, otherwise UTF-8.
    static Encoding Charset(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset)) return new UTF8Encoding(false);
        try { return Encoding.GetEncoding(charset.Trim().Trim('"')); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return new UTF8Encoding(false); }
    }

    /// <summary>
    /// HTML becomes readable text (scripts, styles, comments and tags removed, entities decoded, whitespace collapsed);
    /// any other content (JSON, plain text) is returned as it is, only trimmed.
    /// </summary>
    internal static string Readable(string body, string mediaType = "text/html")
    {
        if (!mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) && !body.TrimStart().StartsWith('<'))
            return body.Trim();
        var text = Regex.Replace(body, "(?is)<(script|style|noscript|svg)\\b.*?</\\1>", " ");
        text = Regex.Replace(text, "(?s)<!--.*?-->", " ");
        text = Regex.Replace(text, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, "[ \\t\\r\\f\\v]+", " ");
        return Regex.Replace(text, "[ \\t]*\\n[ \\t\\n]*", "\\n").Trim();
    }
}