using System.Threading.Channels;

namespace Document_Rag.Services.Services;

public interface IDocumentQueue
{
    void Enqueue(long documentId);
    IAsyncEnumerable<long> DequeueAllAsync(CancellationToken cancellationToken);
}

public sealed class DocumentQueue : IDocumentQueue
{
    private readonly Channel<long> _channel =
        Channel.CreateUnbounded<long>(new UnboundedChannelOptions { SingleReader = true });

    public void Enqueue(long documentId) => _channel.Writer.TryWrite(documentId);

    public IAsyncEnumerable<long> DequeueAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
