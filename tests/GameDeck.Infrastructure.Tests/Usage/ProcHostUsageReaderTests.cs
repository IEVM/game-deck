using GameDeck.Core;
using GameDeck.Core.Usage;
using GameDeck.Infrastructure.Usage;
using Microsoft.Extensions.Time.Testing;

namespace GameDeck.Infrastructure.Tests.Usage;

public sealed class ProcHostUsageReaderTests : IDisposable
{
    // A stand-in for /proc, written as Linux writes these files.
    private readonly DirectoryInfo _proc = Directory.CreateTempSubdirectory("gamedeck-proc-tests-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 20, 0, 0, TimeSpan.Zero));

    public ProcHostUsageReaderTests()
    {
        Write("meminfo", """
            MemTotal:       16777216 kB
            MemFree:         2097152 kB
            MemAvailable:   12582912 kB
            Buffers:          102400 kB
            Cached:          9437184 kB
            SwapTotal:       2097152 kB
            SwapFree:        1048576 kB
            HugePages_Total:       0
            Hugepagesize:       2048 kB
            """);
        Write("stat", """
            cpu  1000 50 300 8000 200 10 20 5 40 0
            cpu0 500 25 150 4000 100 5 10 3 20 0
            cpu1 500 25 150 4000 100 5 10 2 20 0
            intr 123456 0 9 0
            ctxt 987654
            btime 1765900000
            """);
        Write("loadavg", "1.25 0.80 0.50 2/389 12345\n");
        Write("pressure/cpu", """
            some avg10=1.50 avg60=0.80 avg300=0.20 total=123456789
            full avg10=0.00 avg60=0.00 avg300=0.00 total=0
            """);
        Write("pressure/memory", """
            some avg10=0.00 avg60=0.00 avg300=0.00 total=42000000
            full avg10=0.00 avg60=0.00 avg300=0.00 total=21000000
            """);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => _proc.Delete(recursive: true);

    [Fact]
    public async Task Reads_the_host_as_Linux_describes_it()
    {
        var usage = await ReadAsync();

        usage.ShouldBe(new HostUsage(
            ReadAt: _time.GetUtcNow(),
            Memory: MemorySize.FromGibibytes(16),
            MemoryUsed: MemorySize.FromGibibytes(4),
            SwapUsed: MemorySize.FromGibibytes(1),
            Cores: 2,

            // All but the guest time, which user time holds already; busy is all but idle
            // and waiting for the disk.
            CpuTime: TimeSpan.FromSeconds(95.85),
            CpuBusy: TimeSpan.FromSeconds(13.85),
            CpuWait: TimeSpan.FromMicroseconds(123_456_789),
            MemoryWait: TimeSpan.FromSeconds(42),
            Load: 1.25));
    }

    [Fact]
    public async Task Without_pressure_counting_the_waits_are_unknown()
    {
        Directory.Delete(Path.Combine(_proc.FullName, "pressure"), recursive: true);

        var usage = await ReadAsync();

        usage.CpuWait.ShouldBeNull();
        usage.MemoryWait.ShouldBeNull();
        usage.CpuBusy.ShouldBe(TimeSpan.FromSeconds(13.85));
    }

    [Theory]
    [InlineData("meminfo", "MemTotal:       16777216 kB\n")]
    [InlineData("stat", "intr 123456 0 9 0\n")]
    [InlineData("stat", "cpu  1000 50 300\n")]
    [InlineData("loadavg", "")]
    [InlineData("pressure/cpu", "full avg10=0.00 avg60=0.00 avg300=0.00 total=0\n")]
    public async Task A_file_that_does_not_read_as_Linux_writes_it_fails_the_reading(string file, string text)
    {
        Write(file, text);

        await Should.ThrowAsync<InvalidDataException>(ReadAsync());
    }

    [Fact]
    public async Task Reads_the_host_it_runs_on()
    {
        var first = await new ProcHostUsageReader(TimeProvider.System).ReadAsync(Cancellation);
        await Task.Delay(TimeSpan.FromMilliseconds(100), Cancellation);
        var second = await new ProcHostUsageReader(TimeProvider.System).ReadAsync(Cancellation);

        second.Memory.ShouldBeGreaterThan(MemorySize.FromMebibytes(512));
        second.MemoryUsed.ShouldBeInRange(MemorySize.Zero, second.Memory);
        second.Cores.ShouldBeGreaterThanOrEqualTo(Environment.ProcessorCount);
        second.CpuBusy.ShouldBeLessThanOrEqualTo(second.CpuTime);
        second.CpuTime.ShouldBeGreaterThan(first.CpuTime);
        second.CpuBusy.ShouldBeGreaterThanOrEqualTo(first.CpuBusy);
    }

    private Task<HostUsage> ReadAsync() => new ProcHostUsageReader(_time, _proc.FullName).ReadAsync(Cancellation);

    private void Write(string file, string text)
    {
        var path = Path.Combine(_proc.FullName, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
