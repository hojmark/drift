using Drift.Domain;
using Drift.Networking.Core.Abstractions;
using Drift.Networking.Core.Messages;
using Drift.Networking.Grpc.Generated;
using Grpc.Core;
using Microsoft.Extensions.Logging;

namespace Drift.Networking.Core;

public sealed class MessageStream : IMessageStream {
  // Being static is not ideal for testing with multiple Drift instances in the same test process
  private static int _instanceCounter;
  private readonly IAsyncStreamReader<Message> _reader;
  private readonly IAsyncStreamWriter<Message> _writer;
  private readonly OrderedMessageWriter _orderedWriter;
  private readonly MessageDispatcher _dispatcher;
  private readonly ILogger _logger;
  private readonly CancellationTokenSource _connectionCancellation;
  private int _disposeStarted;

  public MessageStream(
    IAsyncStreamReader<Message> reader,
    IAsyncStreamWriter<Message> writer,
    MessageDispatcher dispatcher,
    ILogger logger,
    CancellationToken cancellationToken
  ) : this( reader, writer, dispatcher, logger, ConnectionSide.Inbound, null, cancellationToken ) {
  }

  public MessageStream(
    Uri address,
    IAsyncStreamReader<Message> reader,
    IAsyncStreamWriter<Message> writer,
    MessageDispatcher dispatcher,
    ILogger logger,
    CancellationToken cancellationToken
  ) : this( reader, writer, dispatcher, logger, ConnectionSide.Outbound, address, cancellationToken ) {
  }

  private MessageStream(
    IAsyncStreamReader<Message> reader,
    IAsyncStreamWriter<Message> writer,
    MessageDispatcher dispatcher,
    ILogger logger,
    ConnectionSide side,
    Uri? address,
    CancellationToken cancellationToken
  ) {
    if ( side == ConnectionSide.Inbound && address != null ) {
      throw new Exception( "Inbound connections cannot specify an address" );
    }

    Side = side;
    Address = address;
    _reader = reader;
    _writer = writer;
    _dispatcher = dispatcher;
    _logger = logger;
    // Forward cancellation from the owner while also allowing the stream to cancel itself during disposal.
    _connectionCancellation = CancellationTokenSource.CreateLinkedTokenSource( cancellationToken );
    _orderedWriter = new OrderedMessageWriter( writer, _connectionCancellation.Token );

    ReadTask = Task.Run(
      ReadLoopAsync,
      // The read loop is considering the cancellation token to ensure a clean shutdown. Don't pass it to the task.
      CancellationToken.None
    );
  }

  public int InstanceNo {
    get;
  } = Interlocked.Increment( ref _instanceCounter );

  public ConnectionSide Side {
    get;
  }

  private Uri? Address {
    get;
  }

  public required AgentId RemoteId {
    get;
    init;
  }

  public Task ReadTask {
    get;
    private init;
  }

  public Task SendAsync( Message message ) => _orderedWriter.WriteAsync( message );

  private async Task ReadLoopAsync() {
    _logger.LogDebug( "Read loop starting (waiting)..." );
    var activeDispatches = new List<Task>();

    try {
      await foreach ( var message in _reader.ReadAllAsync( _connectionCancellation.Token ) ) {
        // Process responses inline to preserve arrival order.
        // TODO: Process responses independently of the read loop while preserving order.
        if ( !string.IsNullOrEmpty( message.ReplyTo ) ) {
          await DispatchAsync( message );
        }
        // Process requests concurrently so long-running handlers don't delay reads.
        else {
          activeDispatches.RemoveAll( task => task.IsCompleted );
          activeDispatches.Add( Task.Run(
              () => DispatchAsync( message ),
              // _scheduling_ of the dispatch is not cancellable. The dispatch itself is.
              CancellationToken.None
            )
          );
        }
      }

      _logger.LogDebug( "Read loop ended gracefully (end of stream)" );
    }
    catch ( OperationCanceledException ) {
      // Justification: exception is control flow, not an error
#pragma warning disable S6667
      _logger.LogDebug( "Read loop ended gracefully (cancelled)" );
#pragma warning restore S6667
    }
    catch ( RpcException ) when ( _connectionCancellation.IsCancellationRequested ) {
      // gRPC can surface cancellation as a cancelled RPC rather than an OperationCanceledException.
#pragma warning disable S6667
      _logger.LogDebug( "Read loop ended gracefully (cancelled)" );
#pragma warning restore S6667
    }
    catch ( RpcException ex ) when ( ex.StatusCode == StatusCode.Unavailable ) {
      // Connection loss is expected while an outbound peer is unavailable. Keep the exception at debug level for diagnosis without making normal output noisy.
#pragma warning disable S6667
      _logger.LogDebug( ex, "Read loop ended because the transport was unavailable" );
#pragma warning restore S6667
    }
    catch ( IOException ex ) when ( IsExpectedDisconnect( ex ) ) {
      // The peer can reset the request stream while a short-lived connection is being disposed.
#pragma warning disable S6667
      _logger.LogDebug( ex, "Read loop ended because the transport was closed" );
#pragma warning restore S6667
    }
    catch ( Exception ex ) {
      _logger.LogError( ex, "Read loop failed" );
    }
    finally {
      // Handlers use connection-scoped services and must finish before the connection is disposed.
      await _connectionCancellation.CancelAsync();
      await Task.WhenAll( activeDispatches );
    }
  }

  private async Task DispatchAsync( Message message ) {
    try {
      // TODO ensure this is printed in the output
      using var scope = _logger.BeginScope(
        new Dictionary<string, object?> {
          [nameof(Message.MessageType)] = message.MessageType,
          [nameof(Message.RequestId)] = message.RequestId,
          [nameof(Message.ReplyTo)] = message.ReplyTo
        }
      );
      _logger.LogDebug( "Received {MessageType} message. Dispatching to handler...", message.MessageType );
      await _dispatcher.DispatchAsync( message, this, _connectionCancellation.Token );
      _logger.LogDebug( "Dispatch completed" );
    }
    catch ( OperationCanceledException ) when ( _connectionCancellation.IsCancellationRequested ) {
      // Cancellation is expected when the stream closes.
#pragma warning disable S6667
      _logger.LogDebug( "Message dispatch cancelled" );
#pragma warning restore S6667
    }
    catch ( Exception ex ) {
      _logger.LogError( ex, "Message dispatch failed" );
    }
  }

  private static bool IsExpectedDisconnect( IOException exception ) {
    return exception.Message.Contains( "client reset the request stream", StringComparison.OrdinalIgnoreCase );
  }

  public async ValueTask DisposeAsync() {
    if ( Interlocked.Exchange( ref _disposeStarted, 1 ) != 0 ) {
      return;
    }

    _logger.LogTrace( "Disposing {MessageStream}", this );
    await _connectionCancellation.CancelAsync();
    await ReadTask;
    await _orderedWriter.CloseAsync();

    if ( _writer is IClientStreamWriter<Message> clientWriter ) {
      // I.e., outgoing stream (client initiated)
      // Server streams are automatically completed by the gRPC framework
      await clientWriter.CompleteAsync();
    }

    _connectionCancellation.Dispose();
  }

  public override string ToString() {
    return
      $"{nameof(MessageStream)}[#{InstanceNo}, {nameof(RemoteId)}={RemoteId}, {nameof(Side)}={Side}, {nameof(Address)}={Address?.ToString() ?? "n/a"}]";
  }
}