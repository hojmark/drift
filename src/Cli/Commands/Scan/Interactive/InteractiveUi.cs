using Drift.Cli.Abstractions;
using Drift.Cli.Commands.Scan.Interactive.Input;
using Drift.Cli.Commands.Scan.Interactive.Ui;
using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Commands.Scan.ResultProcessors;
using Drift.Cli.Presentation.Console.Logging;
using Drift.Cli.Presentation.Console.Managers.Abstractions;
using Drift.Domain;
using Drift.Domain.Scan;
using Spectre.Console;

namespace Drift.Cli.Commands.Scan.Interactive;

// TODO keymaps: default, vim, emacs, etc.
// TODO themes: nocolor i.e. black/white, monochrome, default, etc.
internal class InteractiveUi : IAsyncDisposable {
  // Anonymising MACs etc. for GitHub screenshot
  // TODO replace with more generic data simulation
  internal const bool FakeData = false;

  private const int ScrollAmount = 1;
  private static readonly Task NoStatusUpdates = Task.Delay( Timeout.InfiniteTimeSpan );

  private readonly IOutputManager _outputManager;
  private readonly Network? _network;
  private readonly IScanOrchestrator _scanOrchestrator;
  private readonly CoordinatorStatusMonitor? _statusMonitor;
  private readonly ScanLayout _layout;
  private readonly IAnsiConsole _ansiConsole;

  private readonly CancellationTokenSource _running = new();

  // TODO should get IDisposable warning?
  private readonly IConsoleKeyWatcher _consoleKeyWatcher;
  private readonly IConsoleResizeWatcher _consoleResizeWatcher;

  private readonly List<ScanGroup> _scanGroups = [];
  private readonly NetworkScanOptions _scanRequest;
  private readonly IKeyMap _keyMap;

  private readonly LogWatcher _logWatcher;
  private readonly LogView _logView;
  private TaskCompletionSource _logUpdateSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

  private TaskCompletionSource _scanUpdateSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

  private Percentage _progress = Percentage.Zero;

  public InteractiveUi(
    IOutputManager outputManager,
    Network? network,
    string environmentName,
    CoordinatorStatusMonitor? statusMonitor,
    IScanOrchestrator scanOrchestrator,
    NetworkScanOptions scanRequest,
    IKeyMap keyMap,
    bool initialLogExpansion,
    IConsoleKeyWatcher consoleKeyWatcher,
    IConsoleResizeWatcher consoleResizeWatcher
  ) {
    _scanOrchestrator = scanOrchestrator;
    _statusMonitor = statusMonitor;
    _scanRequest = scanRequest;
    _keyMap = keyMap;
    _ansiConsole = outputManager.Normal.GetAnsiConsole();
    var status = statusMonitor is null ? EnvironmentStatus.Local : EnvironmentStatus.Checking;
    _layout = new ScanLayout( network?.Id, environmentName, status, _ansiConsole );
    _outputManager = outputManager;
    _network = network;
    _consoleKeyWatcher = consoleKeyWatcher;
    _consoleResizeWatcher = consoleResizeWatcher;
    _scanOrchestrator.ResultUpdated += OnScanResultUpdated;

    _logWatcher = new LogWatcher( _outputManager );
    _logWatcher.LogUpdated += OnLogUpdated;

    ScanGroupView = new ScanGroupView( () => _layout.AvailableRows );
    _logView = new LogView( () => _layout.AvailableRows );
    _layout.ShowLogs = initialLogExpansion;
  }

  private ScanGroupView ScanGroupView {
    get;
    set;
  }

  public async Task<int> RunAsync( CancellationToken cancellationToken ) {
    await using var cancellationRegistration = cancellationToken.Register( Cancel );

    if ( _ansiConsole.Profile.Capabilities.Interactive ) {
      await _ansiConsole
        .Live( _layout.Renderable )
        .AutoClear( true )
        .StartAsync( ctx => RunLoopAsync( ctx.Refresh ) );
    }
    else {
      // Appends all renderings!
      // Not sure if this is useful outside unit testing. Redirected use would likely not use -i flag.
      await RunLoopAsync( () => _ansiConsole.Write( _layout.Renderable ) );
    }

    return ExitCodes.Success;
  }

  public async ValueTask DisposeAsync() {
    _scanOrchestrator.ResultUpdated -= OnScanResultUpdated;
    _running.Dispose();
    _logWatcher.LogUpdated -= OnLogUpdated;
  }

  private void ProcessInput() {
    var key = _consoleKeyWatcher.Consume();
    if ( key != null ) {
      var action = _keyMap.Map( key.Value );
      Handle( action );
    }
  }

  private Task<NetworkScanResult> StartScanAsync() {
    return _scanOrchestrator.ScanAsync( _scanRequest, _outputManager.GetLogger(), _running.Token );
  }

  private void Cancel() {
    _running.Cancel();
    _logUpdateSignal.TrySetResult();
    _scanUpdateSignal.TrySetResult();
  }

  private async Task RunLoopAsync( Action render ) {
    if ( _running.IsCancellationRequested ) {
      return;
    }

    await UpdateLayoutAsync();
    render();

    // TODO Async scan and log reading started using different patterns
    _ = StartScanAsync();
    await _logWatcher.StartAsync( _running.Token );

    await using var statusMonitor = _statusMonitor;
    statusMonitor?.Start( _running.Token );
    var statusUpdate = statusMonitor?.NextUpdateAsync( _running.Token );

    while ( !_running.IsCancellationRequested ) {
      var keyTask = _consoleKeyWatcher.WaitForKeyAsync();
      var resizeTask = _consoleResizeWatcher.WaitForResizeAsync();
      var logTask = _logUpdateSignal.Task;
      var scanTask = _scanUpdateSignal.Task;
      var statusTask = statusUpdate ?? NoStatusUpdates;

      var completed = await Task.WhenAny( keyTask, resizeTask, logTask, scanTask, statusTask );

      if ( completed == statusUpdate && !_running.IsCancellationRequested ) {
        _layout.SetEnvironmentStatus( await statusUpdate );
        statusUpdate = statusMonitor!.NextUpdateAsync( _running.Token );
      }

      ProcessInput();
      await UpdateLayoutAsync();
      render();
    }
  }

  private void OnLogUpdated( object? sender, string line ) {
    _logView.AddLine( line );
    _logUpdateSignal.TrySetResult();
    _logUpdateSignal = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
  }

  private Task UpdateLayoutAsync() {
    ScanGroupView.Groups = _scanGroups;
    _layout.SetDebug( ScanGroupView.DebugData );
    _layout.SetLog( _logView );
    _layout.SetScanTree( ScanGroupView );
    _layout.SetProgress( _progress );
    return Task.CompletedTask;
  }

  private void Handle( UiAction action ) {
    switch ( action ) {
      case UiAction.Quit:
        _running.Cancel();
        break;
      case UiAction.ScrollUp:
        ScanGroupView.ScrollOffset -= ScrollAmount;
        // TODO should be separately scrollable
        _logView.ScrollOffset -= ScrollAmount;
        break;
      case UiAction.ScrollDown:
        ScanGroupView.ScrollOffset += ScrollAmount;
        // TODO should be separately scrollable
        _logView.ScrollOffset += ScrollAmount;
        break;
      case UiAction.ScrollUpPage:
        ScanGroupView.ScrollOffset -= (int) _layout.AvailableRows;
        _logView.ScrollOffset -= (int) _layout.AvailableRows;
        break;
      case UiAction.ScrollDownPage:
        ScanGroupView.ScrollOffset += (int) _layout.AvailableRows;
        _logView.ScrollOffset += (int) _layout.AvailableRows;
        break;
      case UiAction.MoveUp:
        ScanGroupView.SelectPrevious();
        break;
      case UiAction.MoveDown:
        ScanGroupView.SelectNext();
        break;
      case UiAction.ToggleGroup:
        ScanGroupView.ToggleSelected();
        break;
      case UiAction.RestartScan:
        _scanGroups.Clear();
        StartScanAsync();
        break;
      case UiAction.ToggleLog:
        _layout.ShowLogs = !_layout.ShowLogs;
        break;
      case UiAction.ToggleDebug:
        _layout.ShowDebug = !_layout.ShowDebug;
        break;
      case UiAction.None:
      default:
        break;
    }
  }

  private void OnScanResultUpdated( object? sender, NetworkScanResult scanResult ) {
    try {
      lock ( _scanGroups ) {
        _progress = scanResult.Progress;

        var groups = NetworkScanResultProcessor.Process( scanResult, _network );

        var existing = _scanGroups.ToDictionary( group => group.Key );
        var updated = new List<ScanGroup>();

        foreach ( var group in groups ) {
          if ( existing.TryGetValue( group.Key, out var existingGroup ) ) {
            group.IsExpanded = existingGroup.IsExpanded;
          }

          updated.Add( group );
        }

        _scanGroups.Clear();
        _scanGroups.AddRange( updated );
        _scanUpdateSignal.TrySetResult();
        _scanUpdateSignal = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
      }
    }
    catch ( Exception e ) {
      _running.Cancel();
#pragma warning disable RS0030
      // TODO
      // _outputManager.Normal.WriteLineError( e.ToString() ); //being redirected
      Console.Error.WriteLine( e );
#pragma warning restore RS0030
    }
  }
}