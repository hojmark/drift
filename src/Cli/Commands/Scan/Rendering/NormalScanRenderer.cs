using Drift.Cli.Commands.Scan.Interactive.Ui;
using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Presentation.Console.Managers.Abstractions;
using Drift.Cli.Presentation.Rendering;
using Spectre.Console;

namespace Drift.Cli.Commands.Scan.Rendering;

internal class NormalScanRenderer( INormalOutput console ) : IRenderer<List<ScanGroup>> {
  public void Render( List<ScanGroup> groups ) {
    var trees = TreeRenderer.Render( groups, null, 100000, 0, showAccordionSymbols: false );
    foreach ( var tree in trees ) {
      console.GetAnsiConsole().Write( tree );
      console.GetAnsiConsole().WriteLine();
    }
  }
}