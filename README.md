# MiliConfig Desktop

**MiliConfig Desktop** is a native, upgraded, bug-free **Windows-dedicated multi-core VPN client** built from scratch in **C# WPF** (`net8.0-windows` + `.NET Framework 4.8`) with full support for **Windows 11, Windows 10, and Windows 7 SP1**.

کلاینت بومی، بازنویسی‌شده و بدون باگ **MiliConfig** اختصاصی سیستم‌عامل **ویندوز (ویندوز ۱۱، ویندوز ۱۰ و ویندوز ۷ SP1)** با ظاهر آشنا و تم مشکی نئونی (AMOLED Neon Green)، پشتیبانی کامل از ۵ هسته قدرتمند و رفع ریشه‌ای تمام مشکلات نسخه قدیمی.

## Supported Engines / هسته‌های پشتیبانی‌شده

| Engine | Windows 10 / 11 (x64) | Windows 7 SP1 Legacy (x64) |
|---|---|---|
| **Xray** | MiLi-Core (`v26.12.15-mili.4`) | Win7-Safe Xray (`v1.8.4`, Go 1.20) |
| **Mihomo** | MiLi-Mihomo (`v1.19.35-mili.1`) | — |
| **Concord** | Concord Rust Core (`v0.1.0+3`) | — |
| **Aether** | Aether (`v2.5.0` MASQUE/WARP/Gool/MiM) + Xray HTTP/TUN Bridge | — |
| **Tor** | Tor Expert Bundle (`16.0.4`) + Xray HTTP/TUN Bridge | — |

## Key Engineering Upgrades

- **Zero Port `10808` Conflicts**: `PortAllocator` dynamically reserves guaranteed-free loopback ports so MiliConfig never clashes with v2rayN, Hiddify, FlClash, or Clash Verge.
- **Zero Orphan Core Processes**: Every core process runs inside a native Win32 `ChildJobObject` (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`), guaranteeing instant cleanup on exit or crash.
- **Native Win32 System Proxy Manager**: Automatically backs up and restores Windows Internet Settings (`wininet.dll` + Registry) on disconnect and exit, with seamless TUN-to-Proxy fallback when launched without Administrator privileges.
- **100% Cloudflare Worker & Mili Panel Compatibility**: Zero forced Xray MUX on VLESS/VMess WS, zero forced `ech-opts` / `ech: true` on `.workers.dev` / `.pages.dev`, `alpn: ["http/1.1"]` on WebSocket TLS, SNI fallback (`sni ?? host ?? server`), and automatic node-domain DNS bypass.
- **Instant Native Tunnel Diagnostics & Full Copyable Errors**: Checks `MiliConfig`, `MiliMihomo`, and `MiliConcord` TUN adapters directly via `NetworkInterface` (no slow PowerShell), verifies real end-to-end HTTPS traffic, and displays full copyable error messages + live core logs.

## Build from Source

```powershell
# Windows 10 / 11 (.NET 8)
dotnet build src/MiliConfig.Desktop/MiliConfig.Desktop.csproj -c Release -f net8.0-windows

# Windows 7 SP1 Legacy (.NET Framework 4.8)
dotnet build src/MiliConfig.Desktop/MiliConfig.Desktop.csproj -c Release -f net48

# Unit Tests
dotnet test tests/MiliConfig.Desktop.Tests/MiliConfig.Desktop.Tests.csproj -c Release
```
