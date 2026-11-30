using AwesomeAssertions;
using Reeve.PluginAbstractions.Repairs;

namespace Reeve.PluginAuthoring.TestKit.Tests;

public sealed class InMemoryIssueRegistrySubjectTests
{
    private static IssueReport Report(string code = "device.offline", string? subject = null, string? docsUrl = null, string message = "m") =>
        new() { Code = code, Severity = IssueSeverity.Warning, Message = message, Subject = subject, DocsUrl = docsUrl };

    [Fact]
    public async Task Raise_keeps_issues_for_different_subjects_separate()
    {
        var sut = new InMemoryIssueRegistry();

        await sut.RaiseIssueAsync(Report(subject: "dev-1", message: "one"));
        await sut.RaiseIssueAsync(Report(subject: "dev-2", message: "two"));
        await sut.RaiseIssueAsync(Report(message: "none"));

        sut.OpenIssuesBySubject.Should().HaveCount(3);
        sut.AssertIssueRaised("device.offline", "dev-1").Message.Should().Be("one");
        sut.AssertIssueRaised("device.offline", "dev-2").Subject.Should().Be("dev-2");
        sut.AssertIssueRaised("device.offline").Message.Should().Be("none");
        sut.OpenIssuesFor("device.offline").Should().HaveCount(3);
    }

    [Fact]
    public async Task Re_raising_the_same_subject_updates_instead_of_duplicating()
    {
        var sut = new InMemoryIssueRegistry();

        await sut.RaiseIssueAsync(Report(subject: "dev-1", message: "first"));
        await sut.RaiseIssueAsync(Report(subject: " dev-1 ", message: "second"));

        sut.OpenIssuesFor("device.offline").Should().ContainSingle().Which.Message.Should().Be("second");
    }

    [Fact]
    public async Task Clearing_one_subject_leaves_the_others_open()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync(Report(subject: "dev-1"));
        await sut.RaiseIssueAsync(Report(subject: "dev-2"));
        await sut.RaiseIssueAsync(Report());

        await sut.ClearIssueAsync("device.offline", "dev-1", CancellationToken.None);

        sut.OpenIssuesBySubject.Keys.Should().BeEquivalentTo(new (string, string?)[] { ("device.offline", "dev-2"), ("device.offline", null) });
        sut.AssertIssueCleared("device.offline", "dev-1").Subject.Should().Be("dev-1");
        sut.ClearedIssues.Should().ContainSingle();
    }

    [Fact]
    public async Task Clear_without_a_subject_clears_only_the_issue_without_a_subject()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync(Report(subject: "dev-1"));
        await sut.RaiseIssueAsync(Report());

        await sut.ClearIssueAsync("device.offline");

        sut.OpenIssuesBySubject.Keys.Should().BeEquivalentTo(new (string, string?)[] { ("device.offline", "dev-1") });
        sut.OpenIssues.Should().BeEmpty("OpenIssues lists only no-subject issues");
        sut.AssertIssueCleared("device.offline").Subject.Should().BeNull();
    }

    [Fact]
    public async Task Raise_without_a_subject_is_the_no_subject_issue_and_a_blank_subject_clear_removes_it()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync("device.offline", IssueSeverity.Error, "offline");
        await sut.RaiseIssueAsync(Report(subject: "dev-1"));

        await sut.ClearIssueAsync("device.offline", "   ", CancellationToken.None);

        sut.OpenIssues.Should().BeEmpty();
        sut.AssertIssueRaised("device.offline", "dev-1");
    }

    [Fact]
    public async Task Blank_subject_on_raise_means_no_subject()
    {
        var sut = new InMemoryIssueRegistry();

        await sut.RaiseIssueAsync(Report(subject: "  "));

        sut.AssertIssueRaised("device.offline").Subject.Should().BeNull();
    }

    [Fact]
    public async Task Clearing_an_issue_that_is_not_open_is_a_no_op()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync(Report(subject: "dev-1"));

        await sut.ClearIssueAsync("device.offline", "dev-9", CancellationToken.None);

        sut.OpenIssuesFor("device.offline").Should().ContainSingle();
        sut.ClearedIssues.Should().BeEmpty();
    }

    [Fact]
    public async Task DocsUrl_is_stored_and_blank_means_none()
    {
        var sut = new InMemoryIssueRegistry();

        await sut.RaiseIssueAsync(Report(subject: "a", docsUrl: " https://docs.example.com/fix "));
        await sut.RaiseIssueAsync(Report(subject: "b", docsUrl: " "));

        sut.AssertIssueRaised("device.offline", "a").DocsUrl.Should().Be("https://docs.example.com/fix");
        sut.AssertIssueRaised("device.offline", "b").DocsUrl.Should().BeNull();
    }

    [Fact]
    public async Task Subject_over_256_characters_is_refused_on_raise_and_clear()
    {
        var sut = new InMemoryIssueRegistry();
        var tooLong = new string('x', 257);

        await sut.RaiseIssueAsync(Report(subject: new string('x', 256)));
        var raise = () => sut.RaiseIssueAsync(Report(subject: tooLong));
        var clear = () => sut.ClearIssueAsync("device.offline", tooLong, CancellationToken.None);

        await raise.Should().ThrowAsync<ArgumentException>();
        await clear.Should().ThrowAsync<ArgumentException>();
        sut.OpenIssuesFor("device.offline").Should().ContainSingle();
    }

    [Fact]
    public async Task Subject_with_NUL_is_refused_on_raise_and_clear()
    {
        var sut = new InMemoryIssueRegistry();

        var raise = () => sut.RaiseIssueAsync(Report(subject: "dev\0-1"));
        var clear = () => sut.ClearIssueAsync("device.offline", "dev\0-1", CancellationToken.None);

        await raise.Should().ThrowAsync<ArgumentException>();
        await clear.Should().ThrowAsync<ArgumentException>();
        sut.OpenIssuesBySubject.Should().BeEmpty();
    }

    [Fact]
    public async Task DocsUrl_over_2000_characters_or_with_NUL_is_refused()
    {
        var sut = new InMemoryIssueRegistry();
        var tooLong = "https://docs.example.com/" + new string('a', 2000);

        var long_ = () => sut.RaiseIssueAsync(Report(docsUrl: tooLong));
        var nul = () => sut.RaiseIssueAsync(Report(docsUrl: "https://docs.example.com/a\0b"));

        await long_.Should().ThrowAsync<ArgumentException>();
        await nul.Should().ThrowAsync<ArgumentException>();
        sut.OpenIssuesBySubject.Should().BeEmpty();
    }

    [Theory]
    [InlineData("secret_unreadable")]
    [InlineData("workload.bluetooth.stuck")]
    [InlineData("workload.bluetooth.crashloop")]
    [InlineData("workload.bluetooth.version_skew")]
    [InlineData("workload.bluetooth.parked")]
    [InlineData("workload.bluetooth.rollback_failed")]
    [InlineData("workload.bluetooth.module_swap_incomplete")]
    public async Task Subject_on_a_core_mapped_code_is_refused_on_raise_and_clear(string code)
    {
        var sut = new InMemoryIssueRegistry();

        var raise = () => sut.RaiseIssueAsync(Report(code, subject: "dev-1"));
        var clear = () => sut.ClearIssueAsync(code, "dev-1", CancellationToken.None);

        await raise.Should().ThrowAsync<ArgumentException>();
        await clear.Should().ThrowAsync<ArgumentException>();
        sut.OpenIssuesBySubject.Should().BeEmpty();
    }

    [Fact]
    public async Task Core_mapped_code_without_a_subject_is_accepted_and_a_lookalike_code_takes_a_subject()
    {
        var sut = new InMemoryIssueRegistry();

        await sut.RaiseIssueAsync(Report("workload.bluetooth.stuck"));
        await sut.RaiseIssueAsync(Report("workload..stuck", subject: "dev-1"));
        await sut.RaiseIssueAsync(Report("device.stuck", subject: "dev-1"));

        sut.AssertIssueRaised("workload.bluetooth.stuck");
        sut.OpenIssuesBySubject.Should().HaveCount(3);
    }

    [Theory]
    [InlineData("", "m")]
    [InlineData("  ", "m")]
    [InlineData("c", "")]
    [InlineData("c", "  ")]
    public async Task Blank_code_or_message_is_refused(string code, string message)
    {
        var sut = new InMemoryIssueRegistry();

        var raise = () => sut.RaiseIssueAsync(Report(code, message: message));

        await raise.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Reset_forgets_subject_scoped_issues()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync(Report(subject: "dev-1"));
        await sut.ClearIssueAsync("device.offline", "dev-1", CancellationToken.None);
        await sut.RaiseIssueAsync(Report(subject: "dev-2"));

        sut.Reset();

        sut.OpenIssuesBySubject.Should().BeEmpty();
        sut.ClearedIssues.Should().BeEmpty();
    }

    [Fact]
    public async Task Assertions_name_the_open_subjects_when_the_expectation_is_unmet()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync(Report(subject: "dev-1"));

        var missing = () => sut.AssertIssueRaised("device.offline", "dev-2");
        var stillOpen = () => sut.AssertIssueCleared("device.offline", "dev-1");

        missing.Should().Throw<InvalidOperationException>().WithMessage("*dev-1*");
        stillOpen.Should().Throw<InvalidOperationException>().WithMessage("*still open*");
    }
}
