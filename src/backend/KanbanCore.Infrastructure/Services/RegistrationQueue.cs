using System.Threading.Channels;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Services;

public sealed record RegistrationDeliveryRequest(PendingRegistration Registration, string Otp)
{
    public override string ToString() => "RegistrationDeliveryRequest { [REDACTED] }";
}

public sealed class RegistrationQueue(IOptions<RegistrationOptions> options)
{
    private readonly Channel<RegistrationDeliveryRequest> _requests = Channel.CreateBounded<RegistrationDeliveryRequest>(
        new BoundedChannelOptions(options.Value.QueueCapacity) {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });

    // Public registration requests never wait for SMTP or queue capacity.
    public bool TryEnqueue(RegistrationDeliveryRequest request) => _requests.Writer.TryWrite(request);

    public IAsyncEnumerable<RegistrationDeliveryRequest> ReadAllAsync(CancellationToken ct) => _requests.Reader.ReadAllAsync(ct);
}
