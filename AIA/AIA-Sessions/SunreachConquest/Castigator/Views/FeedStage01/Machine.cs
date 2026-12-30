// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Demeisen.F30.Rig;

public enum CourseId { Advance, Grip, Abort }

public readonly record struct Pose(Vector3 Position, Quaternion Rotation)
{
    public Pose Attach(in Pose local) => new(
        Position + Vector3.Transform(local.Position, Rotation),
        Quaternion.Normalize(Rotation * local.Rotation));
}

public readonly record struct Marker(string Name, int Anchor, double Time);

internal static class Validate
{
    internal static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    internal static string Label(BinaryReader r)
    {
        int length = r.ReadUInt16();
        Require(length > 0 && length <= 160, "Label size");
        byte[] bytes = r.ReadBytes(length);
        Require(bytes.Length == length, "Truncated label");
        foreach (byte value in bytes) Require(value >= 32 && value <= 126, "Label encoding");
        return Encoding.ASCII.GetString(bytes);
    }

    internal static Vector3 Translation(BinaryReader r)
    {
        var v = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(v.LengthSquared() < 10000, "Local translation");
        return v;
    }

    internal static Quaternion Turn(BinaryReader r)
    {
        var q = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(MathF.Abs(q.LengthSquared() - 1) < 0.00001f, "Unit rotation");
        return Quaternion.Normalize(q);
    }

    internal static int Bounded(BinaryReader r, int lo, int hi, string where)
    {
        int value = r.ReadInt32();
        Require(value >= lo && value <= hi, where);
        return value;
    }
}

internal sealed class Curve
{
    internal readonly int Slot;
    internal readonly bool Turn;
    readonly Quaternion[] angles;
    readonly Vector3[] offsets;

    internal Curve(BinaryReader r, int keys, int joints)
    {
        Slot = Validate.Bounded(r, 0, joints-1, "Track slot");
        Turn = Validate.Bounded(r, 0, 1, "Track kind") == 1;
        if (Turn)
        {
            angles = new Quaternion[keys];
            for (int i = 0; i < keys; ++i)
            {
                angles[i] = Validate.Turn(r);
                if (i > 0) Validate.Require(Quaternion.Dot(angles[i-1], angles[i]) >= 0, "Turn seam");
            }
        }
        else
        {
            offsets = new Vector3[keys];
            for (int i = 0; i < keys; ++i) offsets[i] = Validate.Translation(r);
        }
    }

    internal void Write(Span<Pose> local, int i, float u)
    {
        ref var pose = ref local[Slot];
        if (Turn)
        {
            var q = Quaternion.Slerp(angles[i], angles[i+1], u);
            pose = new Pose(pose.Position, Quaternion.Normalize(q));
        }
        else
        {
            // Interpolate about the nearer sample to avoid a loss of significance on long levers.
            Vector3 a = offsets[i], b = offsets[i+1];
            pose = new Pose(u <= .5f ? a + (b-a)*u : b + (a-b)*(1-u), pose.Rotation);
        }
    }
}

public sealed class Clip
{
    readonly float[] times;
    readonly Curve[] curves;
    readonly Marker[] marks;
    public string Name { get; }
    public double Duration => times[^1];
    public int Count => times.Length;
    public ReadOnlySpan<Marker> Events => marks;
    internal ReadOnlySpan<Curve> Channels => curves;
    internal ReadOnlySpan<float> Times => times;

    internal Clip(BinaryReader r, int joints, string expected)
    {
        Name = Validate.Label(r);
        Validate.Require(Name == expected, "Clip order");
        int frames = Validate.Bounded(r, 2, 4096, "Keys");
        int tracks = Validate.Bounded(r, 1, joints * 2, "Channels");
        int events = Validate.Bounded(r, 0, 64, "Events");
        times = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            times[i] = r.ReadSingle();
            Validate.Require(i == 0 ? times[i] == 0 : times[i] > times[i-1] && times[i] <= 120, "Key time");
        }
        var used = new HashSet<(int,bool)>();
        curves = new Curve[tracks];
        for (int i = 0; i < tracks; ++i)
        {
            Curve c = curves[i] = new Curve(r, frames, joints);
            Validate.Require(used.Add((c.Slot, c.Turn)), "Duplicate channel");
        }
        marks = new Marker[events];
        double previous = 0;
        for (int i = 0; i < events; ++i)
        {
            string label = Validate.Label(r);
            int socket = Validate.Bounded(r, -1, joints-1, "Event slot");
            var t = r.ReadDouble();
            Validate.Require(t >= previous && t <= Duration && (socket >= 0 || label == "hit"), "Event");
            marks[i] = new Marker(label, socket, t);
            previous = t;
        }
    }

    internal void Apply(Span<Pose> local, double time)
    {
        if (!(time >= 0 && time <= Duration)) throw new ArgumentOutOfRangeException(nameof(time));
        int i = 0, end = times.Length-1;
        while (end-i > 1)
        {
            int middle = (i+end) >> 1;
            if (times[middle] <= time) i = middle;
            else end = middle;
        }
        float u = (float)((time-times[i]) / ((double)times[i+1]-times[i]));
        foreach (var track in curves) track.Write(local, i, u);
    }

    // Only the caller that owns progression delivers events. Sampling, skin swaps and seeking are silent.
    public ReadOnlySpan<Marker> Crossed(double previous, double now)
    {
        if (!(previous >= -1 && previous <= now && now <= Duration))
            throw new ArgumentOutOfRangeException(nameof(now));
        int first = 0;
        while (first < marks.Length && marks[first].Time <= previous) ++first;
        int end = first;
        while (end < marks.Length && marks[end].Time <= now) ++end;
        return marks.AsSpan(first, end-first);
    }
}

public sealed class Machine
{
    public const string Palette = "a49ca5bac1145aeaed26288b5aabb6c037f90dc11e840d080d1b617c35193e7f";
    readonly string[] labels;
    readonly int[] parents;
    readonly Pose[] rest;
    readonly Clip[] clips;
    public int Joints => labels.Length;
    public string Label(int slot) => labels[slot];
    public int Slot(string label) => Array.IndexOf(labels, label);
    public int Parent(int slot) => parents[slot];
    public Clip this[CourseId id] => clips[(int)id];

    public static Machine Load(string path, string expectedSha)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Validate.Require(stream.Length >= 64 && stream.Length <= 32*1024*1024, "File size");
        using var hash = SHA256.Create();
        string actual = Convert.ToHexString(hash.ComputeHash(stream));
        Validate.Require(String.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase), "Pose bank changed");
        stream.Position = 0;
        return new Machine(stream);
    }

    internal Machine(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.ASCII, true);
        Validate.Require(Encoding.ASCII.GetString(reader.ReadBytes(8)) == "F30MOV01", "File type");
        string rig = Convert.ToHexString(reader.ReadBytes(32));
        Validate.Require(String.Equals(rig, Palette, StringComparison.OrdinalIgnoreCase), "Wrong rig");
        int n = Validate.Bounded(reader, 271, 271, "Joint count");
        labels = new string[n];
        parents = new int[n];
        rest = new Pose[n];
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int k = 0; k < n; ++k)
        {
            labels[k] = Validate.Label(reader);
            Validate.Require(used.Add(labels[k]), "Duplicate slot");
            parents[k] = Validate.Bounded(reader, k == 0 ? -1 : 0, k-1, "Joint parent");
            rest[k] = new Pose(Validate.Translation(reader), Validate.Turn(reader));
        }
        clips = new[] {new Clip(reader,n,"Advance-Turn-Release"), new Clip(reader,n,"Grip"), new Clip(reader,n,"Abort")};
        Validate.Require(stream.Position == stream.Length, "Trailing data");
        Validate.Require(Slot("Procession.Room") == 251 && Parent(251)==6 && Label(6)=="Cathedral", "Crew mount");
        Validate.Require(Slot("Muzzle.Rail.R")==54 && Label(0)=="Mechanism", "Weapon mount");
        CheckGroups();
    }

    void CheckGroups()
    {
        var reserved = new HashSet<int>();
        foreach (var curve in clips[0].Channels) reserved.Add(curve.Slot);
        var hinges = new HashSet<int>();
        for (int i = 1; i <= 2; ++i)
        {
            var slots = new HashSet<int>();
            foreach (var c in clips[i].Channels)
            {
                string key = labels[c.Slot];
                Validate.Require(!reserved.Contains(c.Slot) && c.Turn && key.StartsWith("Claw.L.", StringComparison.Ordinal)
                    && key.EndsWith(".Hinge", StringComparison.Ordinal), "Conflicting claw channel");
                slots.Add(c.Slot);
            }
            Validate.Require(slots.Count == 5 && (i==1 || slots.SetEquals(hinges)), "Incomplete hand");
            if (i==1) hinges = slots;
        }
        var events = clips[0].Events;
        Validate.Require(events.Length==2 && events[0].Name=="fire" && events[0].Anchor==54 &&
            events[1].Name=="hit" && events[1].Anchor < 0, "Weapon event mapping");
    }

    public void Reset(Span<Pose> local)
    {
        if (local.Length!=Joints) throw new ArgumentException("Pose length");
        rest.AsSpan().CopyTo(local);
    }

    // Authored demonstration take. Independent hand overlay, no live order or root motion policy here.
    public void Sample(Span<Pose> local, double time, CourseId? hand = null, double handTime = 0)
    {
        if (hand.HasValue && hand != CourseId.Grip && hand != CourseId.Abort)
            throw new ArgumentException("Invalid hand action");
        Reset(local);
        clips[0].Apply(local, time);
        if (hand.HasValue) this[hand.Value].Apply(local, handTime);
    }

    public void World(ReadOnlySpan<Pose> local, Span<Pose> result)
    {
        if (local.Length!=Joints || result.Length!=Joints || local.Overlaps(result))
            throw new ArgumentException("Frame space");
        result[0]=local[0];
        for (int slot=1; slot<Joints; ++slot) result[slot] = result[parents[slot]].Attach(local[slot]);
    }
}
