using System.Threading.Channels;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Services;

public abstract record RegistrationDeliveryRequest;

public sealed record RegistrationStartDeliveryRequest(PendingRegistration Registration, string Otp) : RegistrationDeliveryRequest
{
    public override string ToString() => "RegistrationStartDeliveryRequest { [REDACTED] }";
}

public sealed record RegistrationResendDeliveryRequest(Guid RegistrationId, string SessionSecret, DateTimeOffset RequestedAt) : RegistrationDeliveryRequest
{
    public override string ToString() => "RegistrationResendDeliveryRequest { [REDACTED] }";
}

public sealed class RegistrationQueue
{
    private readonly Channel<RegistrationDeliveryRequest> _requests;

    public RegistrationQueue(IOptions<RegistrationOptions> options)
    {
        _requests = Channel.CreateBounded<RegistrationDeliveryRequest>(
            new BoundedChannelOptions(options.Value.QueueCapacity) {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = false
            });
    }

    // Public registration requests never wait for SMTP or queue capacity.
    public bool TryEnqueue(RegistrationDeliveryRequest request) => _requests.Writer.TryWrite(request);

    public IAsyncEnumerable<RegistrationDeliveryRequest> ReadAllAsync(CancellationToken ct) => _requests.Reader.ReadAllAsync(ct);
}
