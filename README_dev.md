# Drift CLI Developer README

> [!TIP]
> You are probably looking for the regular [README](./README.md)!

> [!IMPORTANT]
> The details below may describe functionality or concepts that aren’t yet available in released versions.  
> Consider it an outline of the app's intended direction.

## Terminology

- **Spec**  
  A declarative definition of the desired state of network resources.

- **Declared Resource**  
  Any network resource (device, service, subnet, etc.) defined in the spec.

- **Discovered Resource**  
  Any network resource (device, service, subnet, etc.) found on the actual network during scanning.

- **Drift**  
  The difference between the declared state (from the spec) and the discovered state (from the network).

- **Device**  
  A network resource representing a physical or virtual device, identified by IP addresses, MAC address, and/or
  hostname.

- **Service**  
  TBD

- **Subnet**  
  A network resource representing a segment of the network, defined using CIDR notation (e.g., `192.168.1.0/24`).

- **[Device ID](#device-id)**  
  One or more addresses (MAC, IPv4, and/or hostname) that together serve as a unique identifier for a network
  device.

- **Agent**  
  A Drift instance in agent mode (`drift agent start`) that reports network state to a Drift server.
  Agents help ensure full network visibility by uncovering state that's only observable when scanning from specific
  subnets.

- **Server / Coordinator**  
  A Drift instance in server mode (`drift server start`) that hosts the control API and coordinates enrolled agents.
  The codebase refers to the server role as the coordinator.

## Concepts

### Device ID

A **device ID** may consist of one or more MAC, IPv4, and/or hostname addresses. IPv6 device addresses are not supported
in the current spec.

A *discovered* device (on the network) will only match a *declared* device (in the spec) if the device ID matches.

In the spec, addresses under `addresses` contribute to the device ID; addresses under `info` are metadata and do not
affect matching. A discovered device matches when there is at least one common identifying address type and the values
for all common types match.

## Installation Options

### Manual

Download the binary from the [Releases page](https://github.com/hojmark/drift/releases?q=prerelease%3Afalse) and move it
to your preferred
location.

### Linux script (`install.sh`)

Use the installation script to download and install Drift to your workstation, server, or as part of an automation
pipeline.

Arguments, options and environment variables for `install.sh`:

- **(no arguments)**  
  Installs the latest version of Drift. Upgrades the existing binary if already present.

- **`<tag>`** (argument)  
  Installs a specific version of Drift. Upgrades or downgrades if a binary is already present.  
  To find available tags, visit the [Releases page](https://github.com/hojmark/drift/releases?q=prerelease%3Afalse).
  Example tag: `v1.0.0-alpha.42`

- **`--verbose`** (option)  
  Enables verbose output during installation.

- **`DRIFT_INSTALL_DIR`** (environment variable)  
  By default, the script puts the `drift` binary into `/usr/local/bin`. Set this variable to change the installation
  directory.

- **`GITHUB_TOKEN`** (environment variable)  
  Optional. Pass a GitHub personal access token to avoid GitHub API rate limits.

### Windows script (`install.ps1`)

Use the PowerShell installation script to download and install Drift on Windows.
PowerShell 7 (`pwsh`) or later is required. Windows PowerShell 5.1 is not supported.

Named parameters and environment variables for `install.ps1`:

- **(no parameters)**  
  Installs the latest version of Drift. Upgrades the existing binary if already present.

- **`-Version <tag>`** (parameter)  
  Installs a specific version of Drift. Upgrades or downgrades if a binary is already present.  
  To find available tags, visit the [Releases page](https://github.com/hojmark/drift/releases?q=prerelease%3Afalse).
  Example: `-Version v1.0.0-alpha.42`

- **`-InstallDir <path>`** (parameter)  
  Overrides the installation directory. Defaults to `%LOCALAPPDATA%\Programs\drift`.  
  The script will add the chosen directory to the current user's `PATH` automatically if it isn't already present.

- **`DRIFT_INSTALL_DIR`** (environment variable)  
  Alternative to `-InstallDir`. Ignored if `-InstallDir` is passed explicitly.

- **`GITHUB_TOKEN`** (environment variable)  
  Optional. Pass a GitHub personal access token to avoid GitHub API rate limits.

### Container Image

> [!WARNING]
> WIP

- TODO Support reading spec from stdin
- TODO include debug symbols in container image
- NOTE: default to o=log and subnetscanner=fping ?

Local scan:

```sh
docker run -it --rm --network host localhost:5000/drift:dev scan -i
```

Readme flow:

```sh
docker run --rm --network host docker.io/hojmark/drift init > main-site.spec.yaml
cat main-site.spec.yaml | docker run --rm --network host docker.io/hojmark/drift scan -i
```

Agent mode:

```sh
docker run --rm \
  --network host \
  --name drift-agent \
  localhost:5000/drift:dev agent start
```

Server mode:

```sh
docker run --rm \
  --network host \
  --name drift-server \
  localhost:5000/drift:dev server start
```

Both the agent and server command use host networking. If run on the same host, the default agent and server gRPC ports
both use `51515`; change a port or start the server with `--no-agent-port`.

### Package Manager

> [!WARNING]
> WIP

| Package Manager | Format              | Distribution           |
|-----------------|---------------------|------------------------|
| `apt`           | `.deb`              | APT repo?, direct .deb |
| `dnf`           | `.rpm`              | Copr, direct .rpm      |
| `pacman`        | PKGBUILD / `.pkg.*` | AUR, direct .pkg.*     |

## Spec

> [!WARNING]
> WIP

A Drift spec is a declarative definition of the desired state of network resources.

```yaml
TODO
```

### Distributed scanning (preview)

> [!WARNING]
> WIP

Install Drift and start the server and any number of agents (leave them all running):

```bash
# Host 1
drift server start

# Host 2
drift agent start
```

Create `distributed.spec.yaml` on the machine running the CLI, replacing the subnet with the agent's actual directly
attached private IPv4 subnet and the address with an address reachable from the server:

```yaml
version: v1-preview
network:
  subnets:
    - address: 192.168.10.0/24
  devices: [ ]
agents:
  - id: agent_branch
    address: http://192.168.10.2:51515
```

Point the CLI at the server's control API, apply the spec, enroll the declared agent, and scan:

```bash
drift env add branch http://COORDINATOR_HOST:51510
drift env use branch
drift spec apply distributed.spec.yaml
drift enrollment add agent_branch
drift status
drift scan -i
```

The default HTTP/gRPC endpoints have no authentication or TLS; restrict access to a trusted network.
