using System.Collections.Concurrent;
using System.Diagnostics;
using Nexus.Core.Telemetry;
using Xunit;

namespace Nexus.Core.Tests.Telemetry;

/// <summary><see cref="Failures"/> and <see cref="UserPrompts"/> are process-wide, so each test uses an area of its own.</summary>
public sealed class FailuresTests : IDisposable
{
    private readonly string _area = "Test " + Guid.NewGuid().ToString("N");
    private readonly ConcurrentQueue<Failure> _reported = new();

    public FailuresTests() => Failures.Reported += Record;

    public void Dispose()
    {
        Failures.Reported -= Record;
        UserPrompts.Clear(_area);
    }

    private void Record(Failure failure)
    {
        if (failure.Area == _area) _reported.Enqueue(failure);
    }

    private UserPrompt? Prompt => UserPrompts.Current.SingleOrDefault(p => p.Key == _area);

    [Fact]
    public void Reports_the_kind_the_classifier_gives_unless_told_otherwise()
    {
        Failures.Report(_area, new InvalidOperationException());
        Failures.Report(_area, new IOException(), FailureKind.Fault);

        Assert.Equal([FailureKind.Fault, FailureKind.Fault], _reported.Select(f => f.Kind));
        Assert.Null(Prompt);
    }

    [Fact]
    public void Repeats_of_a_failure_are_reported_once()
    {
        for (var i = 0; i < 10; i++) Failures.Report(_area, new InvalidOperationException("same"));

        Assert.Single(_reported);
    }

    [Fact]
    public void A_prompt_is_shown_to_the_user_and_is_never_a_fault()
    {
        Failures.Prompt(_area, "Do this.", new InvalidOperationException());

        Assert.Equal("Do this.", Prompt?.Message);
        Assert.Equal(FailureKind.UserAction, Assert.Single(_reported).Kind);
    }

    [Fact]
    public void A_fixed_problem_takes_its_prompt_down()
    {
        Failures.Prompt(_area, "Do this.");
        UserPrompts.Clear(_area);

        Assert.Null(Prompt);
    }

    [Fact]
    public void A_dismissed_prompt_stays_away_until_the_problem_was_fixed_and_came_back()
    {
        Failures.Prompt(_area, "Do this.");
        UserPrompts.Dismiss(_area);
        Failures.Prompt(_area, "Do this.");
        Assert.Null(Prompt);

        UserPrompts.Clear(_area);
        Failures.Prompt(_area, "Do this.");
        Assert.NotNull(Prompt);
    }

    [Fact]
    public void Never_throws_even_when_a_listener_or_the_exception_does()
    {
        void Broken(Failure failure)
        {
            if (failure.Area == _area) throw new InvalidOperationException("listener");
        }

        Failures.Reported += Broken;
        try { Failures.Report(_area, new UndescribableException()); }
        finally { Failures.Reported -= Broken; }
    }

    [Fact]
    public void Library_faults_arrive_as_failures_while_the_listener_runs()
    {
        using var library = new DiagnosticListener(LibraryFaultListener.ListenerName);
        using (LibraryFaultListener.Start())
            library.Write(LibraryFaultListener.FaultEvent, new KeyValuePair<string, Exception>(_area, new FormatException()));
        library.Write(LibraryFaultListener.FaultEvent, new KeyValuePair<string, Exception>(_area, new ArgumentException()));

        Assert.IsType<FormatException>(Assert.Single(_reported).Exception);
    }

    private sealed class UndescribableException : Exception
    {
        public override string ToString() => throw new InvalidOperationException();
    }
}
