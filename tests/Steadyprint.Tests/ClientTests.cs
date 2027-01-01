using System.Net;
using System.Text;
using Xunit;

namespace Steadyprint.Tests;

public class ClientTests
{
    private const string Html = "<html lang=\"en\"><title>T</title><h1>T</h1><img src=\"a.png\"></html>";

    /// <summary>Gives the answers in turn, the last one again and again, and keeps what it was sent.</summary>
    private sealed class Answers(params (int Status, string Body, (string, string)[] Headers)[] answers) : HttpMessageHandler
    {
        public List<(string Url, string Key, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri!.PathAndQuery, request.Headers.GetValues("X-Api-Key").Single(), body));
            var (status, text, headers) = answers[Math.Min(Requests.Count, answers.Length) - 1];
            var answer = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(text) };
            foreach (var (name, value) in headers)
            {
                answer.Headers.TryAddWithoutValidation(name, value);
            }
            return answer;
        }
    }

    private static readonly (int, string, (string, string)[]) Pdf = (200, "%PDF-1.7", []);

    private static SteadyprintClient Client(Answers answers, int retries = 2) =>
        new("key", new HttpClient(answers), "http://localhost/v1/", retries);

    [Fact]
    public async Task Sends_the_html_with_the_key_and_gives_the_pdf()
    {
        var answers = new Answers(Pdf);
        var result = await Client(answers).RenderAsync("<p>Blåbær</p>", variant: "a-2b");
        Assert.Equal("%PDF-1.7", Encoding.UTF8.GetString(result.Pdf));
        Assert.Null(result.Accessibility);
        Assert.Equal(("/v1/render?variant=a-2b", "key", "<p>Blåbær</p>"), answers.Requests.Single());
    }

    [Fact]
    public async Task Sends_an_invoice_as_two_parts()
    {
        var answers = new Answers(Pdf);
        await Client(answers).RenderInvoiceAsync("<p>1</p>", "<x/>"u8.ToArray(), "xrechnung");
        var request = answers.Requests.Single();
        Assert.Equal("/v1/render?invoice=xrechnung", request.Url);
        Assert.Matches("(?s)name=\"html\".*<p>1</p>.*name=\"xml\".*<x/>", request.Body);
    }

    [Fact]
    public async Task Reads_what_the_html_lacks()
    {
        var answers = new Answers((200, "%PDF", [("X-Accessibility", "failed"), ("X-Accessibility-Findings", "language=1; alt=30 (2, 5, ...)")]));
        var found = (await Client(answers).RenderAsync("", "ua-1")).Accessibility!;
        Assert.Equal("failed", found.Verdict);
        Assert.Equal(["language", "alt"], found.Findings.Select(each => each.Check));
        Assert.Equal([1, 30], found.Findings.Select(each => each.Count));
        Assert.Empty(found.Findings[0].Places);
        Assert.Equal([2, 5], found.Findings[1].Places);
    }

    [Fact]
    public async Task A_refusal_is_an_exception_with_the_status_and_the_findings()
    {
        var answers = new Answers((422, "lacks a title", [("X-Accessibility", "failed"), ("X-Accessibility-Findings", "title=1")]));
        var failure = await Assert.ThrowsAsync<SteadyprintException>(() => Client(answers).RenderAsync("", "ua-1", strict: true));
        Assert.Equal(422, failure.Status);
        Assert.Contains("lacks a title", failure.Message);
        Assert.Equal("title", failure.Accessibility!.Findings.Single().Check);
        Assert.Equal("/v1/render?variant=ua-1&strict=true", answers.Requests.Single().Url);
    }

    [Theory]
    [InlineData("{ \"statusCode\": 401, \"message\": \"Access denied.\" }", "Access denied.")]
    [InlineData("", "")]
    [InlineData("null", "null")]
    [InlineData("[1]", "[1]")]
    [InlineData("{\"message\": 1}", "{\"message\": 1}")]
    [InlineData("{", "{")]
    public async Task A_refusal_of_the_gateway_is_its_sentence_without_the_json_around_it(string body, string sentence)
    {
        var failure = await Assert.ThrowsAsync<SteadyprintException>(() => Client(new Answers((401, body, []))).RenderAsync(""));
        Assert.Equal($"401: {sentence}", failure.Message);
    }

    [Fact]
    public async Task Sends_again_when_the_service_is_full_and_gives_up_after_the_retries()
    {
        (int, string, (string, string)[]) full = (503, "full", [("Retry-After", "0")]);
        var answers = new Answers(full, full, Pdf);
        await Client(answers).RenderAsync("");
        Assert.Equal(3, answers.Requests.Count);

        answers = new Answers(full);
        var failure = await Assert.ThrowsAsync<SteadyprintException>(() => Client(answers, retries: 1).RenderAsync(""));
        Assert.Equal((503, 2), (failure.Status, answers.Requests.Count));
    }

    [Fact]
    public async Task Does_not_wait_for_long()
    {
        var answers = new Answers((429, "later", [("Retry-After", "3600")]));
        await Assert.ThrowsAsync<SteadyprintException>(() => Client(answers).RenderAsync(""));
        Assert.Single(answers.Requests);
    }

    /// <summary>Against a real service, when <c>STEADYPRINT_URL</c> names one; else it does nothing.</summary>
    [Fact]
    public async Task The_service_takes_what_the_client_sends()
    {
        if (Environment.GetEnvironmentVariable("STEADYPRINT_URL") is not { Length: > 0 } url)
        {
            return;
        }
        var client = new SteadyprintClient(Environment.GetEnvironmentVariable("STEADYPRINT_KEY") ?? "none", baseUrl: url);
        Assert.Equal("%PDF-"u8.ToArray(), (await client.RenderAsync(Html)).Pdf[..5]);
        var found = (await client.RenderAsync(Html, "ua-1")).Accessibility!;
        Assert.Equal(("failed", "alt"), (found.Verdict, found.Findings.Single().Check));
        var failure = await Assert.ThrowsAsync<SteadyprintException>(() => client.RenderAsync(Html, "ua-1", strict: true));
        Assert.Equal(422, failure.Status);
        Assert.Equal("%PDF-"u8.ToArray(), (await client.RenderInvoiceAsync(Html, "<rsm:CrossIndustryInvoice/>"u8.ToArray())).Pdf[..5]);
    }
}
