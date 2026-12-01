using Drift.Domain;
using Drift.Networking.Core;
using Drift.Networking.Core.Abstractions;
using Drift.Networking.Core.Messages;
using Drift.Networking.Grpc.Generated;
using Drift.Networking.Tests.Helpers;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace Drift.Networking.Tests;

internal sealed class MessageStreamConcurrencyTests {
  [Test]
  public async Task StatusRequestIsAnsweredWhileScanHandlerIsRunning() {
    var scanStarted = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
    var releaseScan = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
    var handlers = new IMessageHandler[] {
      new TestHandler( "scan", async ( _, ct ) => {
        scanStarted.TrySetResult();
        await releaseScan.Task.WaitAsync( ct );
      } ),
      new TestHandler(
        "status",
        async ( stream, _ ) => await stream.SendAsync( new Message { MessageType = "ready" } )
      )
    };
    var pair = InMemoryDuplexStreamPair.Create<Message, Message>( TestServerCallContext.Create() );
    var writer = new RecordingWriter();
    await using var stream = CreateStream( pair.Server.RequestStream, writer, handlers );

    try {
      await pair.Client.RequestStream.WriteAsync( new Message { MessageType = "scan" } );
      await scanStarted.Task.WaitAsync( TimeSpan.FromSeconds( 5 ) );
      await pair.Client.RequestStream.WriteAsync( new Message { MessageType = "status" } );

      var response = await writer.Written.Task.WaitAsync( TimeSpan.FromSeconds( 1 ) );
      Assert.That( response.MessageType, Is.EqualTo( "ready" ) );
    }
    finally {
      releaseScan.TrySetResult();
    }
  }

  [TestCase( true )]
  [TestCase( false )]
  public async Task ClosingStreamCancelsAndWaitsForActiveHandlers( bool dispose ) {
    var started = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
    var cancelled = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
    var release = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
    var handlers = new IMessageHandler[] {
      new TestHandler( "scan", async ( _, ct ) => {
        started.TrySetResult();
        try {
          await Task.Delay( Timeout.InfiniteTimeSpan, ct );
        }
        catch ( OperationCanceledException ) when ( ct.IsCancellationRequested ) {
          cancelled.TrySetResult();
          await release.Task;
        }
      } )
    };
    var pair = InMemoryDuplexStreamPair.Create<Message, Message>( TestServerCallContext.Create() );
    var stream = CreateStream( pair.Server.RequestStream, new RecordingWriter(), handlers );

    try {
      await pair.Client.RequestStream.WriteAsync( new Message { MessageType = "scan" } );
      await started.Task.WaitAsync( TimeSpan.FromSeconds( 5 ) );

      Task completion;
      if ( dispose ) {
        completion = stream.DisposeAsync().AsTask();
      }
      else {
        await pair.Client.RequestStream.CompleteAsync();
        completion = stream.ReadTask;
      }

      await cancelled.Task.WaitAsync( TimeSpan.FromSeconds( 5 ) );
      Assert.That( completion.IsCompleted, Is.False );
      release.TrySetResult();
      await completion.WaitAsync( TimeSpan.FromSeconds( 5 ) );
    }
    finally {
      release.TrySetResult();
      await stream.DisposeAsync();
    }
  }

  [Test]
  public async Task FinalResponseIsDeliveredAfterInFlightProgressWrite() {
    var pair = InMemoryDuplexStreamPair.Create<Message, Message>( TestServerCallContext.Create() );
    var writer = new BlockingWriter();
    await using var stream = CreateStream( pair.Server.RequestStream, writer, [] );
    var converter = new MessageEnvelopeConverter();
    var requestId = RequestId.New();

    stream.SendFireAndForget( converter, new TestMessage { Payload = "progress" }, requestId );
    await writer.FirstWriteStarted.Task.WaitAsync( TimeSpan.FromSeconds( 5 ) );
    var final = stream.SendAsync( converter, new TestMessage { Payload = "final" }, requestId );

    writer.ReleaseFirstWrite.TrySetResult();
    await final.WaitAsync( TimeSpan.FromSeconds( 5 ) );
    Assert.That(
      writer.Messages.Select( message => converter.FromResponseEnvelope<TestMessage>( message ).Payload ),
      Is.EqualTo( ["progress", "final"] )
    );
  }

  [Test]
  public async Task QueuedWritesAreDeliveredInSubmissionOrder() {
    var pair = InMemoryDuplexStreamPair.Create<Message, Message>( TestServerCallContext.Create() );
    var writer = new BlockingWriter();
    await using var stream = CreateStream( pair.Server.RequestStream, writer, [] );
    var first = stream.SendAsync( new Message { MessageType = "0" } );
    await writer.FirstWriteStarted.Task.WaitAsync( TimeSpan.FromSeconds( 5 ) );
    var queued = Enumerable.Range( 1, 10 )
      .Select( number => stream.SendAsync( new Message { MessageType = number.ToString() } ) )
      .ToArray();

    writer.ReleaseFirstWrite.TrySetResult();
    await Task.WhenAll( queued.Append( first ) ).WaitAsync( TimeSpan.FromSeconds( 5 ) );
    Assert.That(
      writer.Messages.Select( message => message.MessageType ),
      Is.EqualTo( Enumerable.Range( 0, 11 ).Select( number => number.ToString() ) )
    );
  }

  [Test]
  public async Task QueuedWriteContinuesAfterEarlierWriteFails() {
    var pair = InMemoryDuplexStreamPair.Create<Message, Message>( TestServerCallContext.Create() );
    var writer = new BlockingWriter( failFirst: true );
    await using var stream = CreateStream( pair.Server.RequestStream, writer, [] );
    var first = stream.SendAsync( new Message { MessageType = "first" } );
    await writer.FirstWriteStarted.Task.WaitAsync( TimeSpan.FromSeconds( 5 ) );
    var second = stream.SendAsync( new Message { MessageType = "second" } );

    writer.ReleaseFirstWrite.TrySetResult();
    Assert.ThrowsAsync<IOException>( async () => await first );
    await second.WaitAsync( TimeSpan.FromSeconds( 5 ) );
    Assert.That( writer.Messages.Select( message => message.MessageType ), Is.EqualTo( new[] { "second" } ) );
  }

  [Test]
  public async Task DisposalWaitsForInFlightWriteAndCancelsQueuedWrites() {
    var pair = InMemoryDuplexStreamPair.Create<Message, Message>( TestServerCallContext.Create() );
    var writer = new BlockingWriter();
    var stream = CreateStream( pair.Server.RequestStream, writer, [] );
    var disposeStream = new Lazy<Task>( () => stream.DisposeAsync().AsTask() );

    try {
      var first = stream.SendAsync( new Message { MessageType = "first" } );
      await writer.FirstWriteStarted.Task.WaitAsync( TimeSpan.FromSeconds( 5 ) );
      var second = stream.SendAsync( new Message { MessageType = "second" } );
      var disposal = disposeStream.Value;
      await stream.ReadTask.WaitAsync( TimeSpan.FromSeconds( 5 ) );

      Assert.That( disposal.IsCompleted, Is.False );
      writer.ReleaseFirstWrite.TrySetResult();
      await first.WaitAsync( TimeSpan.FromSeconds( 5 ) );
      Assert.CatchAsync<OperationCanceledException>( async () => await second.WaitAsync( TimeSpan.FromSeconds( 5 ) ) );
      await disposal.WaitAsync( TimeSpan.FromSeconds( 5 ) );
      Assert.That( writer.Messages.Select( message => message.MessageType ), Is.EqualTo( new[] { "first" } ) );
      Assert.ThrowsAsync<ObjectDisposedException>( async () => await stream.SendAsync( new Message() ) );
    }
    finally {
      writer.ReleaseFirstWrite.TrySetResult();
      await disposeStream.Value.WaitAsync( TimeSpan.FromSeconds( 5 ) );
    }
  }

  private static MessageStream CreateStream(
    IAsyncStreamReader<Message> reader,
    IAsyncStreamWriter<Message> writer,
    IMessageHandler[] handlers
  ) {
    var logger = NullLogger.Instance;
    var converter = new MessageEnvelopeConverter();
    var dispatcher = new MessageDispatcher( handlers, converter, new MessageResponseCorrelator( logger ), logger );
    return new MessageStream( reader, writer, dispatcher, logger, CancellationToken.None ) {
      RemoteId = AgentId.Parse( "agent_test", null )
    };
  }

  private sealed class TestHandler( string messageType, Func<IMessageStream, CancellationToken, Task> handle )
    : IMessageHandler {
    public string MessageType => messageType;

    public Task DispatchAsync(
      Message envelope,
      IMessageEnvelopeConverter converter,
      IMessageStream stream,
      CancellationToken cancellationToken
    ) => handle( stream, cancellationToken );
  }

  private sealed class BlockingWriter( bool failFirst = false ) : IAsyncStreamWriter<Message> {
    private int _writing;
    private int _attempts;

    public TaskCompletionSource FirstWriteStarted {
      get;
    } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource ReleaseFirstWrite {
      get;
    } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<Message> Messages {
      get;
    } = [];

    public WriteOptions? WriteOptions {
      get;
      set;
    }

    public Task WriteAsync( Message message, CancellationToken cancellationToken ) => WriteAsync( message );

    public async Task WriteAsync( Message message ) {
      if ( Interlocked.Exchange( ref _writing, 1 ) != 0 ) {
        throw new InvalidOperationException( "Concurrent writes are not supported." );
      }

      try {
        var firstAttempt = Interlocked.Increment( ref _attempts ) == 1;
        if ( firstAttempt ) {
          FirstWriteStarted.TrySetResult();
          await ReleaseFirstWrite.Task;
          if ( failFirst ) {
            throw new IOException( "Write failed." );
          }
        }

        Messages.Add( message );
      }
      finally {
        Volatile.Write( ref _writing, 0 );
      }
    }
  }

  private sealed class RecordingWriter : IAsyncStreamWriter<Message> {
    public TaskCompletionSource<Message> Written {
      get;
    } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public WriteOptions? WriteOptions {
      get;
      set;
    }

    public Task WriteAsync( Message message, CancellationToken cancellationToken ) => WriteAsync( message );

    public Task WriteAsync( Message message ) {
      Written.TrySetResult( message );
      return Task.CompletedTask;
    }
  }
}