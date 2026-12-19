using System;
using System.Runtime.CompilerServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public static class SegmentKeys
    {
        public static int Length(int samples, int bones) =>
            samples >= 1 && samples <= SampleLocator.SegmentIntervals + 1 && bones >= 1 && bones <= SampleLocator.MaxBones ? samples * bones : 0;

        public static unsafe AnimationError ExpandCompact(ReadOnlySpan<TrackDescription> tracks, ReadOnlySpan<TrackBlock> blocks, ReadOnlySpan<byte> segment,
            int samples, ReadOnlySpan<Pose> familyReference, Span<Pose> keys)
        {
            var boneCount = familyReference.Length;
            var length = Length(samples, boneCount);
            if (length == 0 || tracks.Length != 2 * boneCount || keys.Length < length)
                return AnimationError.InvalidFrame;
            if (Overlaps(tracks, keys) || Overlaps(blocks, keys) || Overlaps(segment, keys) || Overlaps(familyReference, keys))
                return AnimationError.AliasedBuffers;
            var blockCount = blocks.Length;
            var segLength = segment.Length;
            var nextBlock = 0;
            fixed (TrackDescription* tp = tracks)
            fixed (TrackBlock* bp = blocks)
            fixed (byte* sp = segment)
            fixed (Pose* rp = familyReference)
            fixed (Pose* kp = keys)
            {
                for (var bone = 0; bone < boneCount; bone++)
                {
                    ref readonly var refPose = ref rp[bone];
                    if (!RigidMath.UnitPose(in refPose)
                        || !Fill(tp, bp, blockCount, ref nextBlock, sp, segLength, bone * 2, samples, in refPose, kp + bone, boneCount)
                        || !Fill(tp, bp, blockCount, ref nextBlock, sp, segLength, bone * 2 + 1, samples, in refPose, kp + bone, boneCount))
                        return AnimationError.CorruptData;
                }
            }
            return nextBlock == blockCount ? AnimationError.None : AnimationError.CorruptData;
        }

        static unsafe bool Fill(TrackDescription* tracks, TrackBlock* blocks, int blockCount, ref int nextBlock, byte* bytes, int segLength, int trackIndex,
            int samples, in Pose reference, Pose* keys, int stride)
        {
            ref readonly var track = ref tracks[trackIndex];
            if (!SegmentDecoder.ValidDescription(in track, trackIndex))
                return false;
            var position = track.Channel == TrackChannel.Position;
            if (track.Storage != TrackStorage.Dynamic)
            {
                var value = track.Storage == TrackStorage.Constant ? track.Constant
                    : position ? new Quaternion(reference.Position.X, reference.Position.Y, reference.Position.Z, 0f) : reference.Rotation;
                for (var sample = 0; sample < samples; sample++)
                    Store(keys + sample * stride, position, value);
                return true;
            }
            if (nextBlock >= blockCount)
                return false;
            ref readonly var block = ref blocks[nextBlock++];
            var size = Size(block.Encoding);
            if (size == 0 || position != (block.Encoding == TrackEncoding.Position16 || block.Encoding == TrackEncoding.Position32)
                || block.Offset < 0 || (long)block.Offset + (long)size * samples > segLength)
                return false;
            var data = bytes + block.Offset;
            for (var sample = 0; sample < samples; sample++, data += size)
            {
                if (!Read(data, in block, out var value))
                    return false;
                Store(keys + sample * stride, position, value);
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe void Store(Pose* key, bool position, Quaternion value)
        {
            if (position)
            {
                key->Position = value.Vector;
                key->Scale = Float3.One;
            }
            else
                key->Rotation = value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe bool Read(byte* data, in TrackBlock block, out Quaternion value)
        {
            if (block.Encoding == TrackEncoding.Quaternion8)
                return PackedRotation.Decode(data, out value);
            if (block.Encoding == TrackEncoding.Quaternion32)
            {
                value = Wire.Rotation(data);
                return RigidMath.UnitRotation(value);
            }
            Float3 position;
            if (block.Encoding == TrackEncoding.Position16)
            {
                if (!PackedPosition.Decode(data, block.Min, block.Max, out position))
                {
                    value = default;
                    return false;
                }
            }
            else
                position = Wire.Vector(data);
            value = new Quaternion(position.X, position.Y, position.Z, 0f);
            return position.IsFinite;
        }

        static int Size(TrackEncoding encoding) => encoding == TrackEncoding.Position16 ? 6 : encoding == TrackEncoding.Quaternion8 ? 8
            : encoding == TrackEncoding.Position32 ? 12 : encoding == TrackEncoding.Quaternion32 ? 16 : 0;

        public static unsafe AnimationError Interpolate(ReadOnlySpan<Pose> keys, int bones, int samples, int first, int second, float alpha, Span<Pose> output)
        {
            var length = Length(samples, bones);
            if (length == 0 || keys.Length < length || output.Length < bones || first < 0 || first >= samples || second < 0 || second >= samples
                || !Scalar.IsFinite(alpha) || alpha < 0f || alpha > 1f)
                return AnimationError.InvalidFrame;
            if (Overlaps(keys, output))
                return AnimationError.AliasedBuffers;
            fixed (Pose* kp = keys)
            fixed (Pose* op = output)
            {
                var a = kp + first * bones;
                var b = kp + second * bones;
                for (var bone = 0; bone < bones; bone++)
                {
                    var p0 = a[bone].Position;
                    var position = p0 + (b[bone].Position - p0) * alpha;
                    if (!position.IsFinite)
                        return AnimationError.CorruptData;
                    op[bone] = new Pose { Position = position, Rotation = PoseMath.Nlerp(a[bone].Rotation, b[bone].Rotation, alpha), Scale = Float3.One };
                }
            }
            return AnimationError.None;
        }

        static unsafe bool Overlaps<T>(ReadOnlySpan<T> input, Span<Pose> output) where T : unmanaged
        {
            if (input.IsEmpty || output.IsEmpty)
                return false;
            fixed (T* a = input)
            fixed (Pose* b = output)
                return (byte*)a < (byte*)(b + output.Length) && (byte*)b < (byte*)(a + input.Length);
        }
    }
}
