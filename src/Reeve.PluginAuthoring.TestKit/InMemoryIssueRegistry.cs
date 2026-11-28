using System.Collections.Concurrent;
using System.Globalization;
using Reeve.PluginAbstractions.Repairs;

namespace Reeve.PluginAuthoring.TestKit;

/// <summary>
/// An in-memory <see cref="IPluginIssueRegistry"/>. Issues are keyed by code and optional subject. Raising an open issue
/// again replaces it instead of adding a second one, and clearing an issue that is not open does nothing.
/// </summary>
/// <remarks>
/// <para>
/// Every raise and clear validates and normalises its input the way the host registry does. Code and message must not
/// be blank. The code is trimmed and must be at most 128 characters. The message is trimmed and cut to 2000 characters.
/// A subject is trimmed, at most 256 characters, without NUL, and refused on a code the host maps to a core alert
/// (<c>secret_unreadable</c>, <c>workload.consent_unchecked</c>, and <c>workload.&lt;id&gt;.</c> followed by
/// <c>module_swap_incomplete</c>, <c>stuck</c>, <c>crashloop</c>, <c>version_skew</c>, <c>parked</c>, <c>unavailable</c>
/// or <c>rollback_failed</c>). A <c>DocsUrl</c> must be an absolute HTTPS URL of at most 2000 characters. Raising a
/// <c>workload.&lt;id&gt;.module_swap_incomplete</c> issue needs a non-empty GUID under <c>intentId</c> in its metadata.
/// Invalid input throws <see cref="ArgumentException"/>. A blank subject, <c>DocsUrl</c>, fix hint or repair flow id
/// means none.
/// </para>
/// <para>The registry is thread-safe.</para>
/// </remarks>
public sealed class InMemoryIssueRegistry : IPluginIssueRegistry
{
    private const int MaxCodeLength = 128;
    private const int MaxMessageLength = 2000;
    private const int MaxSubjectLength = 256;
    private const int MaxDocsUrlLength = 2000;

    private const string WorkloadPrefix = "workload.";
    private const string RollIncompleteSuffix = ".module_swap_incomplete";

    private static readonly string[] CoreMappedCodes = ["secret_unreadable", "workload.consent_unchecked"];

    private static readonly string[] CoreMappedWorkloadSuffixes =
        [RollIncompleteSuffix, ".stuck", ".crashloop", ".version_skew", ".parked", ".unavailable", ".rollback_failed"];

    private readonly ConcurrentDictionary<(string Code, string Subject), RecordedIssue> openIssues = new();
    private readonly ConcurrentQueue<RecordedIssue> clearedIssues = new();

    /// <summary>The open issues that have no subject, keyed by code. The result is a copy.</summary>
    public IReadOnlyDictionary<string, RecordedIssue> OpenIssues =>
        openIssues.Where(kv => kv.Key.Subject.Length == 0)
            .ToDictionary(kv => kv.Key.Code, kv => kv.Value, StringComparer.Ordinal);

    /// <summary>Every open issue keyed by code and subject; the subject is <c>null</c> for an issue without one. The result is a copy.</summary>
    public IReadOnlyDictionary<(string Code, string? Subject), RecordedIssue> OpenIssuesBySubject =>
        openIssues.ToDictionary(kv => (kv.Key.Code, kv.Key.Subject.Length == 0 ? (string?)null : kv.Key.Subject), kv => kv.Value);

    /// <summary>The issues that were raised and then cleared, with or without a subject, in the order they were cleared.</summary>
    public IReadOnlyCollection<RecordedIssue> ClearedIssues => clearedIssues.ToArray();

    /// <summary>Every open issue with the given code, whatever its subject. The code is trimmed. The result is a copy.</summary>
    /// <exception cref="ArgumentException">The code is blank or longer than 128 characters.</exception>
    public IReadOnlyCollection<RecordedIssue> OpenIssuesFor(string code)
    {
        var trimmed = NormaliseCode(code);
        return openIssues.Where(kv => string.Equals(kv.Key.Code, trimmed, StringComparison.Ordinal)).Select(kv => kv.Value).ToArray();
    }

    /// <summary>Raises or replaces the issue with this code and no subject. Validates its input as described on the class.</summary>
    /// <exception cref="ArgumentException">The input is invalid.</exception>
    public Task RaiseIssueAsync(
        string code,
        IssueSeverity severity,
        string message,
        string? fixHint = null,
        string? repairFlowId = null,
        IReadOnlyDictionary<string, object?>? metadata = null,
        CancellationToken cancellationToken = default)
    {
        Raise(code, severity, message, fixHint, repairFlowId, metadata, subject: null, docsUrl: null);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Raises or replaces the issue for the report's code and subject, keeping its <see cref="IssueReport.Subject"/> and
    /// <see cref="IssueReport.DocsUrl"/>. Validates its input as described on the class.
    /// </summary>
    /// <exception cref="ArgumentException">The input is invalid.</exception>
    public Task RaiseIssueAsync(IssueReport report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        Raise(report.Code, report.Severity, report.Message, report.FixHint, report.RepairFlowId, report.Metadata, report.Subject, report.DocsUrl);
        return Task.CompletedTask;
    }

    /// <summary>Clears the open issue with this code and no subject. Issues of the code that have a subject stay open.</summary>
    /// <exception cref="ArgumentException">The code is blank or longer than 128 characters.</exception>
    public Task ClearIssueAsync(string code, CancellationToken cancellationToken = default) =>
        ClearIssueAsync(code, null, cancellationToken);

    /// <summary>
    /// Clears the open issue for this code and subject; other subjects of the code stay open. A blank subject clears the
    /// issue without a subject.
    /// </summary>
    /// <exception cref="ArgumentException">The code or subject is invalid, or a subject is given for a core-mapped code.</exception>
    public Task ClearIssueAsync(string code, string? subject, CancellationToken cancellationToken = default)
    {
        var trimmedCode = NormaliseCode(code);
        var normalisedSubject = NormaliseSubject(subject);
        EnsureSubjectSupported(trimmedCode, normalisedSubject);
        if (openIssues.TryRemove((trimmedCode, normalisedSubject ?? string.Empty), out var existing))
        {
            clearedIssues.Enqueue(existing);
        }
        return Task.CompletedTask;
    }

    /// <summary>Returns the open issue with this code and no subject.</summary>
    /// <exception cref="InvalidOperationException">No such issue is open. The message lists the open issues.</exception>
    public RecordedIssue AssertIssueRaised(string code) => AssertIssueRaised(code, null);

    /// <summary>Returns the open issue for this code and subject. A blank subject means the issue without a subject.</summary>
    /// <exception cref="InvalidOperationException">No such issue is open. The message lists the open issues.</exception>
    public RecordedIssue AssertIssueRaised(string code, string? subject)
    {
        var key = Key(code, subject);
        if (openIssues.TryGetValue(key, out var issue))
        {
            return issue;
        }
        throw new InvalidOperationException(
            $"Expected an open issue {Describe(key)}. Currently open: {DescribeOpen()}.");
    }

    /// <summary>Returns the most recently cleared issue with this code and no subject.</summary>
    /// <exception cref="InvalidOperationException">The issue is still open, or was never cleared.</exception>
    public RecordedIssue AssertIssueCleared(string code) => AssertIssueCleared(code, null);

    /// <summary>
    /// Returns the most recently cleared issue for this code and subject. A blank subject means the issue without a
    /// subject.
    /// </summary>
    /// <exception cref="InvalidOperationException">The issue is still open, or was never cleared.</exception>
    public RecordedIssue AssertIssueCleared(string code, string? subject)
    {
        var key = Key(code, subject);
        if (openIssues.ContainsKey(key))
        {
            throw new InvalidOperationException($"Issue {Describe(key)} is still open; expected it to be cleared.");
        }
        var subjectOrNull = key.Subject.Length == 0 ? null : key.Subject;
        var cleared = clearedIssues.LastOrDefault(i =>
            string.Equals(i.Code, key.Code, StringComparison.Ordinal) && string.Equals(i.Subject, subjectOrNull, StringComparison.Ordinal));
        return cleared ?? throw new InvalidOperationException($"Issue {Describe(key)} was never raised or has not been cleared.");
    }

    /// <summary>Forgets every open and cleared issue. Call it between tests that share an instance.</summary>
    public void Reset()
    {
        openIssues.Clear();
        clearedIssues.Clear();
    }

    private void Raise(
        string code,
        IssueSeverity severity,
        string message,
        string? fixHint,
        string? repairFlowId,
        IReadOnlyDictionary<string, object?>? metadata,
        string? subject,
        string? docsUrl)
    {
        var trimmedCode = NormaliseCode(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        var normalisedSubject = NormaliseSubject(subject);
        EnsureSubjectSupported(trimmedCode, normalisedSubject);
        var normalisedDocsUrl = NormaliseDocsUrl(docsUrl);
        if (IsRollIncompleteCode(trimmedCode) && !HasIntentId(metadata))
        {
            throw new ArgumentException("A valid update intent id is required to raise a plugin roll alert.", nameof(metadata));
        }
        var trimmedMessage = message.Trim();
        if (trimmedMessage.Length > MaxMessageLength)
        {
            trimmedMessage = trimmedMessage[..MaxMessageLength];
        }
        openIssues[(trimmedCode, normalisedSubject ?? string.Empty)] = new RecordedIssue(
            trimmedCode,
            severity,
            trimmedMessage,
            string.IsNullOrWhiteSpace(fixHint) ? null : fixHint,
            string.IsNullOrWhiteSpace(repairFlowId) ? null : repairFlowId,
            metadata,
            DateTimeOffset.UtcNow)
        {
            Subject = normalisedSubject,
            DocsUrl = normalisedDocsUrl,
        };
    }

    private static (string Code, string Subject) Key(string code, string? subject)
    {
        ArgumentNullException.ThrowIfNull(code);
        return (code.Trim(), string.IsNullOrWhiteSpace(subject) ? string.Empty : subject.Trim());
    }

    private static string Describe((string Code, string Subject) key) =>
        key.Subject.Length == 0 ? $"'{key.Code}' without a subject" : $"'{key.Code}' with subject '{key.Subject}'";

    private string DescribeOpen()
    {
        var open = openIssues.Values
            .Select(i => i.Subject is null ? i.Code : $"{i.Code} [{i.Subject}]")
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        return open.Length == 0 ? "<none>" : string.Join(", ", open);
    }

    private static string NormaliseCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var trimmed = code.Trim();
        return trimmed.Length > MaxCodeLength
            ? throw new ArgumentException($"Issue code must be {MaxCodeLength} characters or fewer.", nameof(code))
            : trimmed;
    }

    private static string? NormaliseSubject(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return null;
        var trimmed = subject.Trim();
        if (trimmed.Length > MaxSubjectLength)
            throw new ArgumentException($"Subject must be {MaxSubjectLength} characters or fewer.", nameof(subject));
        if (trimmed.Contains('\0'))
            throw new ArgumentException("Subject must not contain a NUL character.", nameof(subject));
        return trimmed;
    }

    private static void EnsureSubjectSupported(string code, string? subject)
    {
        if (subject is not null && IsCoreMappedCode(code))
            throw new ArgumentException("A subject is not supported for issue codes mapped to core alert kinds.", nameof(subject));
    }

    private static string? NormaliseDocsUrl(string? docsUrl)
    {
        if (string.IsNullOrWhiteSpace(docsUrl)) return null;
        var trimmed = docsUrl.Trim();
        if (trimmed.Length > MaxDocsUrlLength
            || trimmed.Contains('\0')
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"DocsUrl must be an absolute HTTPS URL of {MaxDocsUrlLength} characters or fewer.", nameof(docsUrl));
        }
        return trimmed;
    }

    private static bool HasIntentId(IReadOnlyDictionary<string, object?>? metadata) =>
        metadata is not null
        && metadata.TryGetValue("intentId", out var value)
        && Guid.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out var intentId)
        && intentId != Guid.Empty;

    private static bool IsRollIncompleteCode(string code) => WorkloadSuffixOf(code) == RollIncompleteSuffix;

    private static bool IsCoreMappedCode(string code) =>
        CoreMappedCodes.Contains(code, StringComparer.Ordinal) || WorkloadSuffixOf(code) is not null;

    private static string? WorkloadSuffixOf(string code)
    {
        if (!code.StartsWith(WorkloadPrefix, StringComparison.Ordinal)) return null;
        foreach (var suffix in CoreMappedWorkloadSuffixes)
        {
            if (!code.EndsWith(suffix, StringComparison.Ordinal) || code.Length < WorkloadPrefix.Length + suffix.Length) continue;
            return string.IsNullOrWhiteSpace(code[WorkloadPrefix.Length..^suffix.Length]) ? null : suffix;
        }
        return null;
    }
}

/// <summary>One issue as <see cref="InMemoryIssueRegistry"/> recorded it, after trimming and validation.</summary>
/// <param name="Code">The stable code that identifies the condition.</param>
/// <param name="Severity">The severity the plugin gave the issue.</param>
/// <param name="Message">The plain-text summary, trimmed and cut to 2000 characters.</param>
/// <param name="FixHint">The Markdown fix hint the plugin supplied, or null.</param>
/// <param name="RepairFlowId">The repair flow id the plugin supplied, or null.</param>
/// <param name="Metadata">The structured metadata the plugin supplied, or null.</param>
/// <param name="RaisedAtUtc">The time the plugin raised the issue.</param>
public sealed record RecordedIssue(
    string Code,
    IssueSeverity Severity,
    string Message,
    string? FixHint,
    string? RepairFlowId,
    IReadOnlyDictionary<string, object?>? Metadata,
    DateTimeOffset RaisedAtUtc)
{
    /// <summary>The trimmed subject the issue was raised for, or <c>null</c> when it has none.</summary>
    public string? Subject { get; init; }

    /// <summary>The HTTPS documentation link the plugin supplied in an <see cref="IssueReport"/>, or null.</summary>
    public string? DocsUrl { get; init; }
}
