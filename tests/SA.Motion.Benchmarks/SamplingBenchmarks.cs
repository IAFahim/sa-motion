using System.Diagnostics;
using System.Runtime.InteropServices;
using SA.Animation;
using SA.Animation.Content;
using SA.Motion.Numerics;

static class SamplingBenchmarks
{
    public static void Run()
    {
        Measure("dense packed", 64, 1, true);
        Measure("sparse packed", 128, 3, true);
        Measure("dense raw", 64, 1, false);
    }

    static void Measure(string name, int bones, int animatedEvery, bool packed)
    {
        const int frames = 129, count = 32768, rounds = 5;
        const double duration = 2;
        var parents = new int[bones];
        var reference = new Pose[bones];
        var samples = new Pose[bones * frames];
        var root = new RigidPose[frames];
        Array.Fill(root, RigidPose.Identity);
        parents[0] = -1;
        reference[0] = Pose.Identity;
        for (var bone = 1; bone < bones; bone++)
        {
            parents[bone] = (bone - 1) / 2;
            reference[bone] = Pose.Identity;
            reference[bone].Position = new Float3(bone % 2 == 0 ? -.08f : .08f, .1f, 0f);
        }
        for (var frame = 0; frame < frames; frame++)
        {
            reference.CopyTo(samples, frame * bones);
            for (var bone = 1; bone < bones; bone++)
            {
                ref var pose = ref samples[frame * bones + bone];
                if (bone % animatedEvery != 0)
                {
                    if (bone % 5 == 0) pose.Position.Y += .015625f;
                    continue;
                }
                var wave = MathF.Sin(frame * .03125f + bone * .0625f);
                pose.Position.X += wave * .02f;
                pose.Rotation = Quaternion.AxisAngle(new Float3(0f, 1f, 0f), wave * .35f);
            }
        }
        var family = new AssetId(1, 2, 3, 4);
        Check(SharedClipEncoder.Encode(family, parents, reference, samples, frames, duration, false,
            RootPolicy.None, root, [], [], [], packed, CompressionLimits.Default, out var file, out var report));
        Check(SharedClipReader.Load(file, family, reference, out var clip));
        var output = new Pose[bones];
        var times = new double[count];
        for (var i = 0; i < count; i++)
            times[i] = ((i * 26681) & (count - 1)) * duration / count;
        var hash = ContentSha256.Hasher.Create();
        for (var i = 0; i < times.Length; i += 13)
        {
            Check(clip!.Sample(times[i], reference, output));
            hash.Append(MemoryMarshal.AsBytes(output.AsSpan()));
        }
        Span<byte> fileDigest = stackalloc byte[32];
        Span<byte> sampleDigest = stackalloc byte[32];
        ContentSha256.Hash(file, fileDigest);
        hash.Finish(sampleDigest);
        var hashes = Convert.ToHexString(fileDigest) + " " + Convert.ToHexString(sampleDigest);
        RunBatch();
        using var process = Process.GetCurrentProcess();
        var elapsed = new double[rounds];
        var cpu = new double[rounds];
        var allocations = new long[rounds];
        float sum = 0;
        for (var i = 0; i < rounds; i++)
        {
            var cpuBefore = process.TotalProcessorTime;
            var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            sum += RunBatch();
            elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / count;
            allocations[i] = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
            cpu[i] = (process.TotalProcessorTime - cpuBefore).TotalMicroseconds / count;
        }
        Array.Sort(elapsed);
        Array.Sort(cpu);
        Array.Sort(allocations);
        Console.WriteLine($"{name}: {bones} bones, {report.RawFallbackSegments}/{report.Segments} raw fallbacks; {elapsed[rounds / 2]:F3} us/sample, {cpu[rounds / 2]:F3} process CPU us/sample, {allocations[rounds / 2]} B/batch; {sum:R}; {hashes}");

        float RunBatch()
        {
            float acc = 0;
            for (var i = 0; i < times.Length; i++)
            {
                Check(clip!.Sample(times[i], reference, output));
                acc += output[(i & int.MaxValue) % bones].Rotation.W;
            }
            return acc;
        }
    }

    static void Check(AnimationError error)
    {
        if (error != AnimationError.None) throw new InvalidOperationException(error.ToString());
    }
}
