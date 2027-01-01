using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Steadyprint;

/// <summary>Turns HTML into PDF. One client can be used by many threads, for as long as the program runs.</summary>
public sealed class SteadyprintClient
{
    /// <summary>The longest wait before a retry. An answer that asks for more is given to the caller.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    /// <summary>What sends the requests when the caller brings nothing.</summary>
    private static readonly HttpClient Shared = new();

    private readonly string _key;
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly int _retries;

    /// <param name="key">The API key.</param>
    /// <param name="http">What sends the requests, such as one of an <c>IHttpClientFactory</c>.</param>
    /// <param name="baseUrl">The address of the API.</param>
    /// <param name="retries">How many times a 429 or 503 is sent again.</param>
    public SteadyprintClient(string key, HttpClient? http = null, string baseUrl = "https://api.steadyprint.eu/v1", int retries = 2)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        _key = key;
        _http = http ?? Shared;
        _baseUrl = baseUrl.TrimEnd('/');
        _retries = retries;
    }

    /// <summary>Turns an HTML document, with its styles and images in it, into a PDF.</summary>
    /// <param name="html">The document.</param>
    /// <param name="variant">A standard to follow, such as <c>a-2b</c> or <c>ua-1</c>. Not together with <paramref name="version"/>.</param>
    /// <param name="version">The version of an ordinary PDF, such as <c>1.7</c>.</param>
    /// <param name="strict">With <c>ua-1</c> or <c>ua-2</c>: fail with status 422 when the HTML lacks what PDF/UA requires.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <exception cref="SteadyprintException">The answer is not a PDF.</exception>
    public Task<RenderResult> RenderAsync(
        string html, string? variant = null, string? version = null, bool strict = false, CancellationToken cancellationToken = default) =>
        SendAsync(
            [("variant", variant), ("version", version), ("strict", strict ? "true" : null)],
            () => new StringContent(html, Encoding.UTF8, "text/html"),
            cancellationToken);

    /// <summary>Makes a Factur-X, ZUGFeRD or XRechnung file. The XML is carried as it is, and not checked.</summary>
    /// <param name="html">The invoice as people read it.</param>
    /// <param name="xml">The invoice as a Cross Industry Invoice, byte for byte.</param>
    /// <param name="profile"><c>minimum</c>, <c>basic-wl</c>, <c>basic</c>, <c>en16931</c>, <c>extended</c> or <c>xrechnung</c>.</param>
    /// <param name="variant"><c>a-3a</c>, <c>a-3b</c> or <c>a-3u</c>; <c>a-3b</c> when it is not given.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <exception cref="SteadyprintException">The answer is not a PDF.</exception>
    public Task<RenderResult> RenderInvoiceAsync(
        string html, byte[] xml, string profile = "en16931", string? variant = null, CancellationToken cancellationToken = default) =>
        SendAsync(
            [("invoice", profile), ("variant", variant)],
            () => new MultipartFormDataContent
            {
                Part("html", new StringContent(html, Encoding.UTF8, "text/html")),
                Part("xml", new ByteArrayContent(xml)),
            },
            cancellationToken);

    /// <summary>A part of a form with its name in quotes, as curl and browsers write it. .NET leaves them out.</summary>
    private static HttpContent Part(string name, HttpContent content)
    {
        content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = $"\"{name}\"" };
        return content;
    }

    /// <summary>The sentence in a refusal: the service answers with it as it is, the gateway before it as <c>{"message": ...}</c>.</summary>
    private static string Message(string body)
    {
        try
        {
            using var answer = JsonDocument.Parse(body);
            return answer.RootElement.ValueKind == JsonValueKind.Object
                && answer.RootElement.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.String ? message.GetString()! : body;
        }
        catch (JsonException)
        {
            return body;
        }
    }

    /// <summary>Sends one request, and sends it again when the service is full or the plan's rate is reached.</summary>
    private async Task<RenderResult> SendAsync(
        (string Name, string? Value)[] query, Func<HttpContent> body, CancellationToken cancellationToken)
    {
        var parameters = string.Join('&', query.Where(each => each.Value is not null)
            .Select(each => $"{each.Name}={Uri.EscapeDataString(each.Value!)}"));
        var url = $"{_baseUrl}/render{(parameters.Length == 0 ? "" : "?" + parameters)}";
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = body() };
            request.Headers.Add("X-Api-Key", _key);
            using var answer = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var accessibility = Accessibility.FromHeaders(answer.Headers);
            if (answer.IsSuccessStatusCode)
            {
                return new RenderResult(await answer.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false), accessibility);
            }
            var status = (int)answer.StatusCode;
            var wait = answer.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
            if (status is not (429 or 503) || attempt >= _retries || wait > LongestWait)
            {
                var message = await answer.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new SteadyprintException(status, Message(message), accessibility);
            }
            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        }
    }
}
