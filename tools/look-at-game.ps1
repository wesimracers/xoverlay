# Writes down what iRacing or Le Mans Ultimate hands out to other programs, so that the app can be checked with real data.
# It only reads. It changes nothing in the game, sends nothing, and needs no administrator rights.
# The file holds the names of everybody in the session: give it to nobody but the session that builds the app.
#
#   powershell -ExecutionPolicy Bypass -File look-at-game.ps1 -Game iracing -Seconds 120 -Name replay
#   powershell -ExecutionPolicy Bypass -File look-at-game.ps1 -Game lmu -Seconds 120 -Name practice
#
# It also takes a picture of all monitors, so that nobody has to leave the game for it. -Seconds is the time until then:
#   powershell -ExecutionPolicy Bypass -File look-at-game.ps1 -Game picture -Name B2-start -Seconds 3
param([ValidateSet('iracing', 'lmu', 'picture')][string]$Game = 'iracing', [int]$Seconds = $(if ($Game -eq 'picture') { 0 } else { 120 }), [string]$Name = 'look')
$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot 'result'
New-Item -ItemType Directory -Force $folder | Out-Null
if ($Game -eq 'picture') {
    Start-Sleep $Seconds
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    # Without this Windows tells smaller numbers on a monitor that it enlarges, and the picture ends in the middle of the screen.
    Add-Type -Namespace Win -Name Dots -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
    [void][Win.Dots]::SetProcessDPIAware()
    $all = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $picture = New-Object System.Drawing.Bitmap $all.Width, $all.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen($all.X, $all.Y, 0, 0, $picture.Size)
    $file = Join-Path $folder "$Name.png"
    $picture.Save($file)
    return "$($all.Width) x $($all.Height): $file"
}
Add-Type -Language CSharp -TypeDefinition @'
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Threading;

// The file: a line of text, the size of the memory, then pieces (milliseconds, place in the memory, length, bytes). A place of -1 ends one look.
public static class GameLook
{
    static int Int(byte[] from, int at) { return BitConverter.ToInt32(from, at); }

    static void Piece(BinaryWriter to, Stopwatch clock, int start, byte[] bytes, int length)
    {
        to.Write((int)clock.ElapsedMilliseconds); to.Write(start); to.Write(length);
        if (length > 0) to.Write(bytes, 0, length);
    }

    public static string IRacing(string file, int seconds)
    {
        using (var map = MemoryMappedFile.OpenExisting("Local\\IRSDKMemMapFileName", MemoryMappedFileRights.Read))
        using (var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
        using (var zip = new GZipStream(File.Create(file), CompressionLevel.Optimal))
        using (var to = new BinaryWriter(zip))
        {
            to.Write("wsr-look 1 iracing"); to.Write((int)view.Capacity);
            var clock = Stopwatch.StartNew();
            int lastTick = -1, lastText = -1, lastList = -1, rows = 0, texts = 0;
            long nextRow = 0;
            var head = new byte[112];
            while (clock.ElapsedMilliseconds < seconds * 1000L)
            {
                Thread.Sleep(5);
                view.ReadArray(0, head, 0, 112);
                if ((Int(head, 4) & 1) == 0) { Thread.Sleep(200); continue; }
                int text = Int(head, 12), textLength = Int(head, 16), textStart = Int(head, 20), count = Int(head, 24), list = Int(head, 28), buffers = Math.Min(Int(head, 32), 4), length = Int(head, 36);
                int newest = 0;
                for (int i = 1; i < buffers; i++) if (Int(head, 48 + i * 16) > Int(head, 48 + newest * 16)) newest = i;
                int tick = Int(head, 48 + newest * 16), start = Int(head, 52 + newest * 16);
                if (tick == lastTick || clock.ElapsedMilliseconds < nextRow || length <= 0) continue;
                var row = new byte[length];
                view.ReadArray(start, row, 0, length);
                // The game may have written into it meanwhile.
                if (view.ReadInt32(48 + newest * 16) != tick) continue;
                if (count * 65537 + length != lastList)
                {
                    lastList = count * 65537 + length;
                    var names = new byte[count * 144];
                    view.ReadArray(list, names, 0, names.Length);
                    Piece(to, clock, list, names, names.Length);
                }
                if (text != lastText)
                {
                    var words = new byte[textLength];
                    view.ReadArray(textStart, words, 0, words.Length);
                    lastText = text; texts++;
                    Piece(to, clock, textStart, words, words.Length);
                }
                Piece(to, clock, start, row, length);
                Piece(to, clock, 0, head, 112);
                Piece(to, clock, -1, null, 0);
                lastTick = tick; rows++; nextRow = clock.ElapsedMilliseconds + 45;
            }
            return rows + " rows and " + texts + " texts";
        }
    }

    // Le Mans Ultimate writes what people say to each other between its contacts and penalties. The whole line goes, wherever it stands, and what is left of older ones too.
    static void LeaveOutChat(byte[] memory)
    {
        for (int at = 1; at < memory.Length - 4; at++)
        {
            if (memory[at] != 'C' || memory[at + 1] != 'h' || memory[at + 2] != 'a' || memory[at + 3] != 't' || (memory[at - 1] != '<' && memory[at - 1] != '/')) continue;
            int from = at, to = at;
            while (from > 0 && memory[from - 1] != '\n' && memory[from - 1] != 0) from--;
            while (to < memory.Length && memory[to] != '\n' && memory[to] != 0) to++;
            for (int i = from; i < to; i++) memory[i] = (byte)' ';
            at = to;
        }
    }

    public static string Pages(string name, string file, int seconds)
    {
        const int page = 1024;
        using (var map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read))
        using (var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
        using (var zip = new GZipStream(File.Create(file), CompressionLevel.Optimal))
        using (var to = new BinaryWriter(zip))
        {
            int size = (int)view.Capacity, looks = 0;
            to.Write("wsr-look 1 " + name); to.Write(size);
            byte[] before = new byte[size], now = new byte[size], piece = new byte[page];
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < seconds * 1000L)
            {
                view.ReadArray(0, now, 0, size);
                LeaveOutChat(now);
                for (int at = 0; at < size; at += page)
                {
                    int length = Math.Min(page, size - at), i = 0;
                    if (looks > 0) while (i < length && before[at + i] == now[at + i]) i++;
                    if (i == length) continue;
                    Buffer.BlockCopy(now, at, piece, 0, length);
                    Piece(to, clock, at, piece, length);
                }
                Piece(to, clock, -1, null, 0);
                Buffer.BlockCopy(now, 0, before, 0, size);
                looks++;
                Thread.Sleep(90);
            }
            return looks + " looks at " + size + " bytes";
        }
    }
}
'@
$file = Join-Path $folder ("{0}-{1}-{2:HHmmss}.look" -f $Game, $Name, (Get-Date))
try {
    "Looking for $Seconds seconds. Go on in the game."
    $what = if ($Game -eq 'iracing') { [GameLook]::IRacing($file, $Seconds) } else { [GameLook]::Pages('LMU_Data', $file, $Seconds) }
    "$what, $([int]((Get-Item $file).Length / 1KB)) KB: $file"
}
catch [System.IO.FileNotFoundException] {
    "The game shows nothing yet. iRacing: load a session or a replay first. Le Mans Ultimate: Settings, Gameplay, Enable Plugins, then start the game again."
}
