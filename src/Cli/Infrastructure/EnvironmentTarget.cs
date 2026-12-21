using Drift.Cli.Abstractions;

namespace Drift.Cli.Infrastructure;

internal enum EnvironmentTargetKind {
  Local,
  Server
}

internal sealed record EnvironmentTarget {
  private EnvironmentTarget( string name, EnvironmentTargetKind kind, Uri? serverAddress ) {
    Name = name;
    Kind = kind;
    ServerAddress = serverAddress;
  }

  public string Name {
    get;
  }

  public EnvironmentTargetKind Kind {
    get;
  }

  public Uri? ServerAddress {
    get;
  }

  public static EnvironmentTarget Local {
    get;
  } = new(BuiltInEnvironmentNames.Local, EnvironmentTargetKind.Local, null);

  public static EnvironmentTarget ForServer( string name, Uri address ) {
    return new EnvironmentTarget( name, EnvironmentTargetKind.Server, address );
  }
}