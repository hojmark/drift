using System.Net;

namespace Drift.Scanning.Scanners;

internal static class HostnameResolver {
  public static async Task<string?> GetHostNameAsync( IPAddress ip, int timeoutMs = 15 ) {
    try {
      var task = Dns.GetHostEntryAsync( ip );
      if ( await Task.WhenAny( task, Task.Delay( timeoutMs ) ) != task ) {
        return null;
      }

      return ( await task ).HostName;
    }
    catch {
      return null;
    }
  }
}