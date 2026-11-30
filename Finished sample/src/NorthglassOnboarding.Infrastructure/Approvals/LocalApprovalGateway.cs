using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Infrastructure.Approvals;

/// <summary>
/// A local simulator for the approval platform. It records each request in
/// memory and hands
/// back a reference, as the real platform would. When an approver answers on
/// the Simulators
/// page, it calls the application back over HTTP, through the same callback
/// endpoint a real
/// platform would use, and it can deliver the same answer again to show a
/// duplicate. It knows
/// nothing about the case beyond what it was asked, so it will happily deliver
/// an answer for a
/// case that has moved on; deciding whether that answer still applies is the
/// application's job.
/// It forgets everything, and restarts its numbering at APR-0001, when the
/// process stops.
/// </summary>
public sealed class LocalApprovalGateway(TimeProvider timeProvider) : IApprovalGateway
{
    private static readonly JsonSerializerOptions CallbackJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly Lock _gate = new();
    private readonly List<Entry> _requests = [];

    /// <summary>Every request the simulator has received since it started,
    /// oldest first.</summary>
    public IReadOnlyList<SimulatedApproval> Requests
    {
        get { lock (_gate) { return [.. _requests.Select(entry => entry.Snapshot())]; } }
    }

    public Task<ApprovalRequestReference> RequestApprovalAsync(ApprovalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            var reference = new ApprovalRequestReference($"APR-{_requests.Count + 1:D4}");
            _requests.Add(new Entry(reference.ExternalReference,
                request,
                timeProvider.GetUtcNow()));
            return Task.FromResult(reference);
        }
    }

    /// <summary>The approver answers. The answer is delivered to <paramref
    /// name="callbackUri"/> straight away.</summary>
    public Task<SimulatedDelivery> AnswerAsync(string reference,
        ApprovalOutcome outcome,
        HttpClient client,
        Uri callbackUri,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var entry = Find(reference);
            if (entry.Answer is not null)
            {
                throw new InvalidOperationException($"{reference} was already answered. Use Deliver " +
                    $"again to repeat the callback.");
            }

            entry.Answer = outcome;
        }

        return DeliverAsync(reference,
            client,
            callbackUri,
            cancellationToken);
    }

    /// <summary>Delivers the answer already given once more, as a platform
    /// retrying a callback would.</summary>
    public Task<SimulatedDelivery> DeliverAgainAsync(string reference,
        HttpClient client,
        Uri callbackUri,
        CancellationToken cancellationToken = default) =>
        DeliverAsync(reference,
            client,
            callbackUri,
            cancellationToken);

    private async Task<SimulatedDelivery> DeliverAsync(string reference,
        HttpClient client,
        Uri callbackUri,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(callbackUri);

        ApprovalCallback callback;
        lock (_gate)
        {
            var entry = Find(reference);
            var answer = entry.Answer
                ?? throw new InvalidOperationException($"{reference} has not been answered yet.");

            callback = new ApprovalCallback(reference,
                entry.Request.CaseId,
                answer,
                entry.Request.ApproverName,
                $"{answer} in the approval platform simulator.");
        }

        using var response = await client.PostAsJsonAsync(callbackUri,
            callback,
            CallbackJson,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var delivery = new SimulatedDelivery(timeProvider.GetUtcNow(),
            (int)response.StatusCode,
            body);

        lock (_gate)
        {
            Find(reference).Deliveries.Add(delivery);
        }

        return delivery;
    }

    private Entry Find(string reference) =>
        _requests.FirstOrDefault(entry => entry.Reference == reference)
        ?? throw new KeyNotFoundException($"The approval platform simulator has no request {reference}.");

    private sealed class Entry(string reference,
        ApprovalRequest request,
        DateTimeOffset receivedAt)
    {
        public string Reference { get; } = reference;

        public ApprovalRequest Request { get; } = request;

        public DateTimeOffset ReceivedAt { get; } = receivedAt;

        public ApprovalOutcome? Answer { get; set; }

        public List<SimulatedDelivery> Deliveries { get; } = [];

        public SimulatedApproval Snapshot() => new(Reference,
            Request,
            ReceivedAt,
            Answer,
            [.. Deliveries]);
    }
}

/// <summary>One request as the approval platform simulator holds it.</summary>
public sealed record SimulatedApproval(string Reference,
    ApprovalRequest Request,
    DateTimeOffset ReceivedAt,
    ApprovalOutcome? Answer,
    IReadOnlyList<SimulatedDelivery> Deliveries);

/// <summary>One callback the simulator delivered, and how the application
/// answered it.</summary>
public sealed record SimulatedDelivery(DateTimeOffset DeliveredAt,
    int StatusCode,
    string Response);
