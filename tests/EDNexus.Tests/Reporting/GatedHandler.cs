using Xunit;
using System.Collections.Concurrent;
using System.Net;

namespace EDNexus.Tests.Reporting;

/// <summary>
/// A fake service that answers only when told to. Each request is recorded as it arrives and then waits
/// for the test, so what happens "while a request is under way" needs no sleeps. A request whose token is
/// cancelled ends as a real one would.
/// </summary>
internal sealed class GatedHandler : HttpMessageHandler
{
    /// <summary>One request that has arrived.</summary>
    internal sealed class Request(string body)
    {
        private readonly TaskCompletionSource<HttpResponseMessage> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Body => body;
        public bool WasCancelled { get; private set; }

        public void Answer(HttpStatusCode status, string text = "")
            => _answer.TrySetResult(new HttpResponseMessage(status) { Content = new StringContent(text) });

        public void Fail() => _answer.TrySetException(new HttpRequestException("connection lost"));

        internal async Task<HttpResponseMessage> WaitAsync(CancellationToken ct)
        {
            try { return await _answer.Task.WaitAsync(ct); }
            catch (OperationCanceledException) { WasCancelled = true; throw; }
        }
    }

    private readonly ConcurrentQueue<Request> _all = new();
    private readonly SemaphoreSlim _arrived = new(0);
    private int _taken;

    private volatile Tuple<HttpStatusCode, string>? _answerAll;

    /// <summary>Answers every request that is waiting, and from now on each one as it arrives.</summary>
    public void AnswerAll(HttpStatusCode status, string text = "")
    {
        _answerAll = Tuple.Create(status, text);
        foreach (var request in _all) request.Answer(status, text);
    }

    public IReadOnlyList<Request> Requests => _all.ToArray();

    /// <summary>The next request not yet returned by this method, once it arrives.</summary>
    public async Task<Request> NextAsync()
    {
        Assert.True(await _arrived.WaitAsync(TimeSpan.FromSeconds(10)), "no request arrived");
        return Requests[_taken++];
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var arrived = new Request(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
        _all.Enqueue(arrived);
        if (_answerAll is { } answer) arrived.Answer(answer.Item1, answer.Item2);
        _arrived.Release();
        return await arrived.WaitAsync(cancellationToken);
    }
}
