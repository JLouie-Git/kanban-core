using System.Threading.Channels;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Services;

public sealed class PasswordRecoveryQueue
{
    private readonly Channel<string> _requests;

    public PasswordRecoveryQueue(IOptions<PasswordRecoveryOptions> options)
    {
        _requests = Channel.CreateBounded<string>(
            new BoundedChannelOptions(options.Value.QueueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = false
            });
    }

    // Never wait for delivery capacity on the public request path.
    public bool TryEnqueue(string email) => _requests.Writer.TryWrite(email);

    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken ct) => _requests.Reader.ReadAllAsync(ct);
}
