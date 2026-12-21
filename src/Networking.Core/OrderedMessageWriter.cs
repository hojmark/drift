using Drift.Networking.Grpc.Generated;
using Grpc.Core;

namespace Drift.Networking.Core;

/// <summary>
/// Serializes writes in the order they are submitted to an <see cref="IAsyncStreamWriter{Message}"/>.
/// gRPC requires callers to coordinate writes.
/// See <see cref="IAsyncStreamWriter{Message}.WriteAsync(Message, CancellationToken)"/>.
/// </summary>
internal sealed class OrderedMessageWriter( IAsyncStreamWriter<Message> writer, CancellationToken cancellationToken ) {
  private readonly Lock _lock = new();
  private Task _lastWrite = Task.CompletedTask;
  private bool _closed;

  public Task WriteAsync( Message message ) {
    Task previous;
    var completed = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );

    lock ( _lock ) {
      if ( _closed ) {
        return Task.FromException( new ObjectDisposedException( nameof(MessageStream) ) );
      }

      previous = _lastWrite;
      _lastWrite = completed.Task;
    }

    return WriteAfterAsync( previous, message, completed );
  }

  public Task CloseAsync() {
    lock ( _lock ) {
      _closed = true;
      return _lastWrite;
    }
  }

  private async Task WriteAfterAsync( Task previous, Message message, TaskCompletionSource completed ) {
    try {
      await previous;
      cancellationToken.ThrowIfCancellationRequested();
      await writer.WriteAsync( message, cancellationToken );
    }
    finally {
      // A failed write must not prevent later writes from leaving the queue.
      completed.TrySetResult();
    }
  }
}