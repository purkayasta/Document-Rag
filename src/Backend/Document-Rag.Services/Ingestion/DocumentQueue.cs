using System.Threading.Channels;

namespace Document_Rag.Services.Ingestion;

public interface IDocumentQueue
{
    /// <summary>Enqueues a document for background processing.</summary>
    void Enqueue(long documentId);

    /// <summary>Streams document IDs from the queue as they become available.</summary>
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
