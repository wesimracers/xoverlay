using System.Net;
using System.Net.Sockets;
using Microsoft.Win32;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Doctor;

namespace Wsr.App.Tests;

/// <summary>For one trial on the build machine.</summary>
public sealed class Trial
{
    [Fact]
    public async Task Look()
    {
        var said = new List<string>();
        var xml = WindowsLog.LastCrash("wesimracers.exe", DateTimeOffset.Now.AddMinutes(-20));
        said.Add($"entry: {xml}");
        said.Add($"fault: {(xml is null ? null : Fault.OfWindows(xml))} {string.Join(" / ", xml is null ? [] : Fault.OfWindows(xml)?.Where ?? [])}");
        const string place = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        foreach (var key in new[] { $@"HKEY_LOCAL_MACHINE\{place}", $@"HKEY_CURRENT_USER\{place}", $@"HKEY_CURRENT_USER\{place}\NonPackaged" }) said.Add($"{key}: {Registry.GetValue(key, "Value", null)}");
        if (Environment.GetEnvironmentVariable("LINKS") is not null)
        {
            using var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            foreach (var length in new[] { 1000, 2000, 2083, 2084, 2200, 6000 })
            {
                var start = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/l{length}?x=";
                WindowsDesktop.OpenLink(start + new string('a', length - start.Length - 1) + "z");
                var arrived = "nothing arrived";
                using var patience = new CancellationTokenSource(25000);
                try
                {
                    while (arrived == "nothing arrived")
                    {
                        using var client = await server.AcceptTcpClientAsync(patience.Token);
                        var buffer = new byte[32768];
                        var text = "";
                        while (!text.Contains("\r\n\r\n", StringComparison.Ordinal))
                        {
                            var read = await client.GetStream().ReadAsync(buffer, patience.Token);
                            if (read == 0) break;
                            text += System.Text.Encoding.ASCII.GetString(buffer, 0, read);
                        }
                        await client.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray(), patience.Token);
                        var line = text.Split("\r\n")[0];
                        if (line.Contains($"/l{length}?", StringComparison.Ordinal)) arrived = $"arrived with {line.Split(' ')[1].Length + start.IndexOf("/l", 8, StringComparison.Ordinal)} letters, {(line.Contains("az HTTP", StringComparison.Ordinal) ? "whole" : "CUT")}";
                    }
                }
                catch (OperationCanceledException)
                {
                }
                said.Add($"address of {length} letters: {arrived}");
            }
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("SAID")!, said);
    }
}
