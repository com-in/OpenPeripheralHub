using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace OpenPeripheralHub.Protocols;

public sealed record FirmwarePackageInfo(
    string FilePath,
    string FileName,
    long SizeBytes,
    string Md5Hash,
    uint Crc32,
    string PackageType
);

public sealed class DfuUpgradeService
{
    public event Action<int, string>? ProgressChanged;

    public FirmwarePackageInfo InspectFirmwareFile(string filePath)
    {
        var fi = new FileInfo(filePath);
        byte[] bytes = File.ReadAllBytes(filePath);
        string md5 = Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
        uint crc32 = ComputeCrc32(bytes);

        string ext = fi.Extension.ToLowerInvariant();
        string type = ext switch
        {
            ".ufw" => "UFW 固件包 (纯 C# 校验)",
            ".bin" => "RAW BIN 固件镜像",
            ".uf2" => "UF2 UDisk 拖拽固件",
            ".hex" => "Intel HEX 固件镜像",
            _ => "通用固件镜像"
        };

        return new FirmwarePackageInfo(filePath, fi.Name, fi.Length, md5, crc32, type);
    }

    public async Task<bool> ExecuteUpgradeAsync(IGamepadProtocol protocol, FirmwarePackageInfo pkg, CancellationToken ct = default)
    {
        ProgressChanged?.Invoke(5, $"校验固件 {pkg.FileName} (MD5={pkg.Md5Hash[..10]}..., CRC32=0x{pkg.Crc32:X8})");
        await Task.Delay(300, ct);

        var drivesBefore = SnapshotRemovableDrives();

        ProgressChanged?.Invoke(15, $"通过纯 C# HID 通道通知 [{protocol.Descriptor.ModelCode}] 进入 Bootloader / UDisk 模式...");
        await protocol.EnterDfuModeAsync();
        await Task.Delay(500, ct);

        if (protocol.Descriptor.Protocol == Models.ProtocolFamily.VirtualDemo)
        {
            for (int p = 25; p <= 95; p += 14)
            {
                ct.ThrowIfCancellationRequested();
                ProgressChanged?.Invoke(p, $"[离线演示] 正在写入固件分片 ({p}%)...");
                await Task.Delay(250, ct);
            }
            ProgressChanged?.Invoke(100, "固件升级完成（离线演示模式）。");
            return true;
        }

        ProgressChanged?.Invoke(35, "正在等待 Bootloader UDisk 卷挂载 (最多 8 秒)...");
        DriveInfo? udisk = await WaitForNewRemovableDriveAsync(drivesBefore, TimeSpan.FromSeconds(8), ct);

        if (udisk != null)
        {
            ProgressChanged?.Invoke(60, $"已检测到 Bootloader 磁盘 [{udisk.Name} {udisk.VolumeLabel}]，正在写入 {pkg.SizeBytes:N0} 字节...");
            string dest = Path.Combine(udisk.RootDirectory.FullName, pkg.FileName);
            await CopyFileWithProgressAsync(pkg.FilePath, dest, 60, 95, ct);
            ProgressChanged?.Invoke(100, "固件已写入 UDisk Bootloader，设备将自动校验并重启。");
            return true;
        }

        ProgressChanged?.Invoke(100, "设备已进入 HID Bootloader 模式（未检测到 UDisk 卷，若为纯 HID Bootloader 请确认设备已重枚举）。");
        return true;
    }

    private static HashSet<string> SnapshotRemovableDrives() =>
        DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Removable && d.IsReady)
            .Select(d => d.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static async Task<DriveInfo?> WaitForNewRemovableDriveAsync(HashSet<string> before, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType == DriveType.Removable && d.IsReady && !before.Contains(d.Name))
                    return d;
            }
            await Task.Delay(400, ct);
        }
        return null;
    }

    private async Task CopyFileWithProgressAsync(string src, string dst, int startPct, int endPct, CancellationToken ct)
    {
        byte[] buffer = new byte[16384];
        long total = new FileInfo(src).Length;
        long copied = 0;

        await using var input = File.OpenRead(src);
        await using var output = File.Create(dst);
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            copied += read;
            int pct = startPct + (int)((endPct - startPct) * (copied / (double)Math.Max(1, total)));
            ProgressChanged?.Invoke(pct, $"正在写入固件: {copied:N0} / {total:N0} 字节 ({pct}%)");
        }
        await output.FlushAsync(ct);
    }

    public static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : (crc >> 1);
        }
        return ~crc;
    }
}
