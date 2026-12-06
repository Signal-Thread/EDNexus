using System.Net;
using System.Text;
using EDNexus.Core.Radio;
using Xunit;

namespace EDNexus.Tests.Radio;

public class IcyStreamTitleTests
{
    /// <summary>An ICY body: <paramref name="metaInt"/> bytes of "audio" before each metadata block.</summary>
    private static byte[] Body(int metaInt, params string?[] blocks)
    {
        var ms = new MemoryStream();
        foreach (var block in blocks)
        {
            ms.Write(new byte[metaInt]);
            if (block is null) { ms.WriteByte(0); continue; }
            var bytes = Encoding.UTF8.GetBytes(block);
            var len = (bytes.Length + 15) / 16;
            ms.WriteByte((byte)len);
            ms.Write(bytes);
            ms.Write(new byte[len * 16 - bytes.Length]); // NUL padding
        }
        return ms.ToArray();
    }

    [Theory]
    [InlineData("StreamTitle='Artist - Song';StreamUrl='';", "Artist - Song")]
    [InlineData("StreamTitle='Don't Stop - Band';", "Don't Stop - Band")]
    [InlineData("StreamTitle='';", "")]
    [InlineData("StreamTitle=' Padded ';StreamUrl='http://x';", "Padded")]
    [InlineData("StreamUrl='http://x';", null)]
    public void Parses_the_stream_title(string metadata, string? expected)
        => Assert.Equal(expected, IcyStreamTitle.ParseStreamTitle(metadata));

    [Fact]
    public async Task Reads_the_title_from_the_first_metadata_block()
    {
        using var body = new MemoryStream(Body(100, "StreamTitle='Artist - Song';"));
        Assert.Equal("Artist - Song", await IcyStreamTitle.ReadFromStreamAsync(body, 100, default));
    }

    [Fact]
    public async Task Skips_an_empty_block_and_reads_the_next()
    {
        using var body = new MemoryStream(Body(64, null, "StreamTitle='Second';"));
        Assert.Equal("Second", await IcyStreamTitle.ReadFromStreamAsync(body, 64, default));
    }

    [Fact]
    public async Task A_stream_that_ends_early_gives_no_title()
    {
        using var body = new MemoryStream(new byte[50]);
        Assert.Null(await IcyStreamTitle.ReadFromStreamAsync(body, 100, default));
    }

    [Fact]
    public void Latin1_titles_are_not_mangled()
    {
        var bytes = Encoding.Latin1.GetBytes("StreamTitle='Sigur Rós';");
        Assert.Equal("StreamTitle='Sigur Rós';", IcyStreamTitle.Decode(bytes));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Last;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            return Task.FromResult(respond(request));
        }
    }

    [Fact]
    public async Task Asks_for_metadata_and_honours_icy_metaint()
    {
        var handler = new Handler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Body(32, "StreamTitle='Live Song';")),
            };
            resp.Headers.TryAddWithoutValidation("icy-metaint", "32");
            return resp;
        });
        using var http = new HttpClient(handler);

        var title = await IcyStreamTitle.ReadAsync(new Uri("https://example.invalid/stream"), http: http);

        Assert.Equal("Live Song", title);
        Assert.Equal("1", handler.Last!.Headers.GetValues("Icy-MetaData").Single());
    }

    [Fact]
    public async Task A_stream_without_icy_metadata_or_a_failing_server_gives_null()
    {
        using var noIcy = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[10]) }));
        Assert.Null(await IcyStreamTitle.ReadAsync(new Uri("https://example.invalid/a"), http: noIcy));

        using var down = new HttpClient(new Handler(_ => throw new HttpRequestException("down")));
        Assert.Null(await IcyStreamTitle.ReadAsync(new Uri("https://example.invalid/b"), http: down));
    }
}
