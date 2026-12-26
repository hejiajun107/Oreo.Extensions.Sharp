using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Oreo.Extensions;

/// <summary>
/// Deterministic codec for the VUI1 headless UI bridge frames
/// (<see cref="UiSubmitFrame"/>, <see cref="UiEventFrame"/>, <see cref="UiPaintFrame"/>).
/// All integers are little-endian; strings are a u32 UTF-8 byte length followed
/// by strict UTF-8 bytes. Encoding never depends on reflection, locale,
/// process state or hash-code ordering. Decoding validates lengths, node
/// kinds, property kinds, paint op kinds, bool/flag values, zero inline event
/// data and trailing bytes, and throws <see cref="UiWireFormatException"/> (or
/// returns false from <see cref="TryDecode"/>) instead of allocating from
/// untrusted sizes. Unknown event kinds are intentionally preserved as
/// forward-compatible values and ignored by <c>UiBridge.Dispatch</c>.
/// </summary>
public static class UiWire
{
    private const byte Magic0 = (byte)'V';
    private const byte Magic1 = (byte)'U';
    private const byte Magic2 = (byte)'I';
    private const byte Magic3 = (byte)'1';

    private const ushort SubmitTagCreate = 1;
    private const ushort SubmitTagSet = 2;
    private const ushort SubmitTagSetText = 3;
    private const ushort SubmitTagRemove = 4;

    private const ushort MaxInitProps = 32;

    /// <summary>UTF-8 without BOM that rejects invalid byte sequences and lone surrogates.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Encodes one frame. Invalid caller data throws <see cref="ArgumentException"/>.</summary>
    public static byte[] Encode(UiWireFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return frame switch
        {
            UiSubmitFrame submit => EncodeSubmit(submit),
            UiEventFrame events => EncodeEvents(events),
            UiPaintFrame paint => EncodePaint(paint),
            _ => throw new ArgumentException($"unsupported frame type {frame.GetType().Name}", nameof(frame)),
        };
    }

    /// <summary>Decodes one frame and requires it to consume every byte.</summary>
    /// <exception cref="UiWireFormatException">The buffer is not a valid VUI1 frame.</exception>
    public static UiWireFrame Decode(ReadOnlySpan<byte> bytes)
    {
        if (!TryDecode(bytes, out var frame, out var error))
            throw new UiWireFormatException(error ?? "invalid UI bridge frame");
        return frame!;
    }

    /// <summary>Non-throwing decode for untrusted input.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> bytes, out UiWireFrame? frame, out string? error)
    {
        frame = null;
        error = null;
        try
        {
            frame = DecodeCore(bytes);
            return true;
        }
        catch (UiWireFormatException ex)
        {
            frame = null;
            error = ex.Message;
            return false;
        }
    }

    private static byte[] EncodeSubmit(UiSubmitFrame frame)
    {
        var ops = frame.Ops ?? throw new ArgumentException("submit ops must not be null", nameof(frame));
        if (ops.Count > UiProtocol.MaxRecordsPerFrame)
            throw new ArgumentException($"submit has {ops.Count} ops; limit is {UiProtocol.MaxRecordsPerFrame}", nameof(frame));
        var writer = new WireWriter();
        WriteHeader(writer, UiWireFrameKind.Submit, frame.Frame, ops.Count);
        for (var i = 0; i < ops.Count; i++)
        {
            switch (ops[i])
            {
                case null:
                    throw new ArgumentException($"submit op {i} is null", nameof(frame));
                case UiCreateNode create:
                {
                    var error = SerialError(create.Serial) ?? ParentSerialError(create.ParentSerial) ?? NodeKindError(create.Kind);
                    if (error != null) throw new ArgumentException($"submit op {i}: {error}", nameof(frame));
                    var init = create.Init ?? throw new ArgumentException($"submit op {i}: Init must not be null", nameof(frame));
                    if (init.Count > MaxInitProps)
                        throw new ArgumentException($"submit op {i}: {init.Count} initial properties exceed limit {MaxInitProps}", nameof(frame));
                    writer.WriteUInt16(SubmitTagCreate);
                    writer.WriteUInt32((uint)create.Serial);
                    writer.WriteUInt32((uint)create.ParentSerial);
                    writer.WriteUInt16((ushort)create.Kind);
                    writer.WriteUInt16((ushort)init.Count);
                    for (var p = 0; p < init.Count; p++)
                    {
                        var value = init[p];
                        var valueError = NumericPropError(value.Prop) ?? NumericValueError(value.Prop, value.Value);
                        if (valueError != null) throw new ArgumentException($"submit op {i} init {p}: {valueError}", nameof(frame));
                        writer.WriteUInt16((ushort)value.Prop);
                        writer.WriteInt64(value.Value);
                    }
                    break;
                }
                case UiSetProp set:
                {
                    var error = SerialError(set.Serial) ?? NumericPropError(set.Prop) ?? NumericValueError(set.Prop, set.Value);
                    if (error != null) throw new ArgumentException($"submit op {i}: {error}", nameof(frame));
                    writer.WriteUInt16(SubmitTagSet);
                    writer.WriteUInt32((uint)set.Serial);
                    writer.WriteUInt16((ushort)set.Prop);
                    writer.WriteInt64(set.Value);
                    break;
                }
                case UiSetText text:
                {
                    var error = SerialError(text.Serial) ?? TextPropError(text.Prop);
                    if (error != null) throw new ArgumentException($"submit op {i}: {error}", nameof(frame));
                    if (text.Text == null) throw new ArgumentException($"submit op {i}: SetText value must not be null", nameof(frame));
                    writer.WriteUInt16(SubmitTagSetText);
                    writer.WriteUInt32((uint)text.Serial);
                    writer.WriteUInt16((ushort)text.Prop);
                    writer.WriteString(text.Text);
                    break;
                }
                case UiRemoveNode remove:
                {
                    var error = SerialError(remove.Serial);
                    if (error != null) throw new ArgumentException($"submit op {i}: {error}", nameof(frame));
                    writer.WriteUInt16(SubmitTagRemove);
                    writer.WriteUInt32((uint)remove.Serial);
                    break;
                }
                default:
                    throw new ArgumentException($"submit op {i} has unsupported type {ops[i].GetType().Name}", nameof(frame));
            }
        }
        return writer.ToArray();
    }

    private static byte[] EncodeEvents(UiEventFrame frame)
    {
        var events = frame.Events ?? throw new ArgumentException("events must not be null", nameof(frame));
        if (events.Count > UiProtocol.MaxRecordsPerFrame)
            throw new ArgumentException($"event batch has {events.Count} records; limit is {UiProtocol.MaxRecordsPerFrame}", nameof(frame));
        var writer = new WireWriter();
        WriteHeader(writer, UiWireFrameKind.Events, frame.Frame, events.Count);
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            writer.WriteInt32((int)ev.Kind);
            writer.WriteInt32(ev.Source);
            writer.WriteInt64(ev.Reference);
            writer.WriteInt32(ev.Id);
            writer.WriteInt32(ev.Value);
            writer.WriteInt32(0); // data offset
            writer.WriteInt32(0); // data_len; bridge v1 has no inline delivery area
        }
        return writer.ToArray();
    }

    private static byte[] EncodePaint(UiPaintFrame frame)
    {
        var commands = frame.Commands ?? throw new ArgumentException("paint commands must not be null", nameof(frame));
        if (commands.Count > UiProtocol.MaxRecordsPerFrame)
            throw new ArgumentException($"paint frame has {commands.Count} commands; limit is {UiProtocol.MaxRecordsPerFrame}", nameof(frame));
        var writer = new WireWriter();
        WriteHeader(writer, UiWireFrameKind.Paint, frame.Frame, commands.Count);
        for (var i = 0; i < commands.Count; i++)
        {
            var command = commands[i];
            var error = PaintNodeError(command.Node) ?? PaintKindError(command.Kind);
            if (error != null) throw new ArgumentException($"paint command {i}: {error}", nameof(frame));
            writer.WriteUInt32((uint)command.Node);
            writer.WriteUInt16((ushort)command.Kind);
            writer.WriteByte(command.Clip.HasValue ? (byte)1 : (byte)0);
            WriteRect(writer, command.Rect);
            if (command.Clip.HasValue) WriteRect(writer, command.Clip.Value);
            writer.WriteByte(command.Color.R);
            writer.WriteByte(command.Color.G);
            writer.WriteByte(command.Color.B);
            writer.WriteByte(command.Color.A);
            writer.WriteInt32(command.Align);
            writer.WriteByte(command.Enabled ? (byte)1 : (byte)0);
            writer.WriteString(command.Text);
        }
        return writer.ToArray();
    }

    private static void WriteHeader(WireWriter writer, UiWireFrameKind kind, long frame, int count)
    {
        writer.WriteByte(Magic0);
        writer.WriteByte(Magic1);
        writer.WriteByte(Magic2);
        writer.WriteByte(Magic3);
        writer.WriteUInt16(UiProtocol.Version);
        writer.WriteUInt16((ushort)kind);
        writer.WriteInt64(frame);
        writer.WriteUInt32((uint)count);
    }

    private static void WriteRect(WireWriter writer, UiPixelRect rect)
    {
        writer.WriteInt32(rect.X);
        writer.WriteInt32(rect.Y);
        writer.WriteInt32(rect.Width);
        writer.WriteInt32(rect.Height);
    }

    private static UiWireFrame DecodeCore(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < UiProtocol.FrameHeaderSize)
            throw Error($"truncated frame header: need {UiProtocol.FrameHeaderSize} bytes, have {bytes.Length}");
        var reader = new WireReader(bytes);
        if (reader.ReadByte() != Magic0 || reader.ReadByte() != Magic1 || reader.ReadByte() != Magic2 || reader.ReadByte() != Magic3)
            throw Error("bad magic: expected 'VUI1'");
        var version = reader.ReadUInt16();
        if (version != UiProtocol.Version)
            throw Error($"unsupported bridge version {version} (expected {UiProtocol.Version})");
        var kind = (UiWireFrameKind)reader.ReadUInt16();
        var frame = reader.ReadInt64();
        var count = reader.ReadUInt32();
        if (count > (uint)UiProtocol.MaxRecordsPerFrame)
            throw Error($"record count {count} exceeds limit {UiProtocol.MaxRecordsPerFrame}");
        UiWireFrame result = kind switch
        {
            UiWireFrameKind.Submit => ReadSubmit(ref reader, frame, count),
            UiWireFrameKind.Events => ReadEvents(ref reader, frame, count),
            UiWireFrameKind.Paint => ReadPaint(ref reader, frame, count),
            _ => throw Error($"unknown frame kind {(ushort)kind}"),
        };
        reader.ExpectEnd();
        return result;
    }

    private static UiSubmitFrame ReadSubmit(ref WireReader reader, long frame, uint count)
    {
        var ops = new List<UiSubmitOp>(Math.Min((int)count, 256));
        for (var i = 0; i < count; i++)
        {
            var tag = reader.ReadUInt16();
            switch (tag)
            {
                case SubmitTagCreate:
                {
                    var serial = ReadSerial(ref reader, "create serial");
                    var parent = ReadParentSerial(ref reader);
                    var kind = (UiNodeKind)reader.ReadUInt16();
                    var kindError = NodeKindError(kind);
                    if (kindError != null) throw Error($"submit op {i}: {kindError}");
                    var initCount = reader.ReadUInt16();
                    if (initCount > MaxInitProps)
                        throw Error($"submit op {i}: {initCount} initial properties exceed limit {MaxInitProps}");
                    var init = new UiPropValue[initCount];
                    for (var p = 0; p < initCount; p++)
                    {
                        var prop = (UiProp)reader.ReadUInt16();
                        var propError = NumericPropError(prop);
                        if (propError != null) throw Error($"submit op {i} init {p}: {propError}");
                        var value = reader.ReadInt64();
                        var valueError = NumericValueError(prop, value);
                        if (valueError != null) throw Error($"submit op {i} init {p}: {valueError}");
                        init[p] = new UiPropValue(prop, value);
                    }
                    ops.Add(new UiCreateNode(serial, parent, kind, init));
                    break;
                }
                case SubmitTagSet:
                {
                    var serial = ReadSerial(ref reader, "set serial");
                    var prop = (UiProp)reader.ReadUInt16();
                    var propError = NumericPropError(prop);
                    if (propError != null) throw Error($"submit op {i}: {propError}");
                    var value = reader.ReadInt64();
                    var valueError = NumericValueError(prop, value);
                    if (valueError != null) throw Error($"submit op {i}: {valueError}");
                    ops.Add(new UiSetProp(serial, prop, value));
                    break;
                }
                case SubmitTagSetText:
                {
                    var serial = ReadSerial(ref reader, "set-text serial");
                    var prop = (UiProp)reader.ReadUInt16();
                    var propError = TextPropError(prop);
                    if (propError != null) throw Error($"submit op {i}: {propError}");
                    ops.Add(new UiSetText(serial, prop, reader.ReadString()));
                    break;
                }
                case SubmitTagRemove:
                    ops.Add(new UiRemoveNode(ReadSerial(ref reader, "remove serial")));
                    break;
                default:
                    throw Error($"submit op {i}: unknown op tag {tag}");
            }
        }
        return new UiSubmitFrame(frame, ops);
    }

    private static UiEventFrame ReadEvents(ref WireReader reader, long frame, uint count)
    {
        var events = new List<UiClientEvent>(Math.Min((int)count, 64));
        for (var i = 0; i < count; i++)
        {
            var kind = reader.ReadInt32();
            var source = reader.ReadInt32();
            var reference = reader.ReadInt64();
            var id = reader.ReadInt32();
            var value = reader.ReadInt32();
            var data = reader.ReadInt32();
            var dataLength = reader.ReadInt32();
            if (data != 0 || dataLength != 0)
                throw Error($"event {i}: inline data is not supported in bridge v1 (data={data}, data_len={dataLength})");
            events.Add(new UiClientEvent((UiEventKind)kind, source, reference, id, value));
        }
        return new UiEventFrame(frame, events);
    }

    private static UiPaintFrame ReadPaint(ref WireReader reader, long frame, uint count)
    {
        var commands = new List<UiPaintCommand>(Math.Min((int)count, 64));
        for (var i = 0; i < count; i++)
        {
            var node = (int)reader.ReadUInt32();
            var nodeError = PaintNodeError(node);
            if (nodeError != null) throw Error($"paint command {i}: {nodeError}");
            var kind = (UiPaintOpKind)reader.ReadUInt16();
            var kindError = PaintKindError(kind);
            if (kindError != null) throw Error($"paint command {i}: {kindError}");
            var hasClip = reader.ReadByte();
            if (hasClip > 1) throw Error($"paint command {i}: clip flag must be 0 or 1, got {hasClip}");
            var rect = ReadRect(ref reader);
            UiPixelRect? clip = hasClip == 1 ? ReadRect(ref reader) : null;
            var color = new UiColor(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
            var align = reader.ReadInt32();
            var enabled = reader.ReadByte();
            if (enabled > 1) throw Error($"paint command {i}: enabled flag must be 0 or 1, got {enabled}");
            var text = reader.ReadString();
            commands.Add(new UiPaintCommand(node, kind, rect, color, text.Length == 0 ? null : text, align, enabled == 1, clip));
        }
        return new UiPaintFrame(frame, commands);
    }

    private static UiPixelRect ReadRect(ref WireReader reader) =>
        new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());

    private static int ReadSerial(ref WireReader reader, string what)
    {
        var raw = reader.ReadUInt32();
        if (raw == 0 || raw > int.MaxValue) throw Error($"{what} {raw} is outside 1..{int.MaxValue}");
        return (int)raw;
    }

    private static int ReadParentSerial(ref WireReader reader)
    {
        var raw = reader.ReadUInt32();
        if (raw > int.MaxValue) throw Error($"parent serial {raw} is outside 0..{int.MaxValue}");
        return (int)raw;
    }

    private static string? SerialError(int serial) =>
        serial >= 1 ? null : $"node serial {serial} must be positive";

    private static string? ParentSerialError(int parent) =>
        parent >= 0 ? null : $"parent serial {parent} must not be negative";

    private static string? NodeKindError(UiNodeKind kind) =>
        (ushort)kind <= (ushort)UiNodeKind.External ? null : $"unknown node kind {(ushort)kind}";

    private static string? NumericPropError(UiProp prop)
    {
        switch (prop)
        {
            case UiProp.X:
            case UiProp.Y:
            case UiProp.Width:
            case UiProp.Height:
            case UiProp.Visible:
            case UiProp.Enabled:
            case UiProp.Clickable:
            case UiProp.Hoverable:
            case UiProp.Focusable:
            case UiProp.SourceX:
            case UiProp.SourceY:
            case UiProp.SourceWidth:
            case UiProp.SourceHeight:
            case UiProp.Tint:
                return null;
            case UiProp.Name:
            case UiProp.Label:
            case UiProp.Art:
                return $"property {prop} is text and must be sent with SetText";
            default:
                return $"unknown property id {(ushort)prop}";
        }
    }

    private static string? TextPropError(UiProp prop)
    {
        switch (prop)
        {
            case UiProp.Name:
            case UiProp.Label:
            case UiProp.Art:
                return null;
            case UiProp.X:
            case UiProp.Y:
            case UiProp.Width:
            case UiProp.Height:
            case UiProp.Visible:
            case UiProp.Enabled:
            case UiProp.Clickable:
            case UiProp.Hoverable:
            case UiProp.Focusable:
            case UiProp.SourceX:
            case UiProp.SourceY:
            case UiProp.SourceWidth:
            case UiProp.SourceHeight:
            case UiProp.Tint:
                return $"property {prop} is numeric and must be sent with SetProp";
            default:
                return $"unknown property id {(ushort)prop}";
        }
    }

    private static string? NumericValueError(UiProp prop, long value)
    {
        switch (prop)
        {
            case UiProp.X:
            case UiProp.Y:
            case UiProp.Width:
            case UiProp.Height:
                return value is >= int.MinValue and <= int.MaxValue
                    ? null
                    : $"property {prop} value {value} is outside Int32";
            case UiProp.Visible:
            case UiProp.Enabled:
            case UiProp.Clickable:
            case UiProp.Hoverable:
            case UiProp.Focusable:
                return value is 0 or 1 ? null : $"property {prop} expects bool 0 or 1, got {value}";
            case UiProp.SourceX:
            case UiProp.SourceY:
            case UiProp.SourceWidth:
            case UiProp.SourceHeight:
                return value is >= 0 and <= int.MaxValue ? null : $"property {prop} value {value} must be in 0..{int.MaxValue}";
            case UiProp.Tint:
                return value is >= 0 and <= uint.MaxValue ? null : $"property {prop} value {value} must be in 0..{uint.MaxValue}";
            default:
                return $"property {prop} is not numeric";
        }
    }

    private static string? PaintNodeError(int node) =>
        node >= 1 ? null : $"node serial {node} must be positive";

    private static string? PaintKindError(UiPaintOpKind kind)
    {
        switch (kind)
        {
            case UiPaintOpKind.Fill:
            case UiPaintOpKind.Image:
            case UiPaintOpKind.Text:
            case UiPaintOpKind.External:
                return null;
            default:
                return $"unknown paint op kind {(ushort)kind}";
        }
    }

    private static UiWireFormatException Error(string message) => new(message);

    private sealed class WireWriter
    {
        private readonly ArrayBufferWriter<byte> _buffer = new();

        public void WriteByte(byte value)
        {
            var span = _buffer.GetSpan(1);
            span[0] = value;
            _buffer.Advance(1);
        }

        public void WriteUInt16(ushort value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(_buffer.GetSpan(2), value);
            _buffer.Advance(2);
        }

        public void WriteUInt32(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(_buffer.GetSpan(4), value);
            _buffer.Advance(4);
        }

        public void WriteInt32(int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(_buffer.GetSpan(4), value);
            _buffer.Advance(4);
        }

        public void WriteInt64(long value)
        {
            BinaryPrimitives.WriteInt64LittleEndian(_buffer.GetSpan(8), value);
            _buffer.Advance(8);
        }

        public void WriteString(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                WriteUInt32(0);
                return;
            }
            int byteCount;
            try
            {
                byteCount = StrictUtf8.GetByteCount(value);
            }
            catch (EncoderFallbackException)
            {
                throw new ArgumentException("string contains invalid UTF-16 (unpaired surrogate)");
            }
            if (byteCount > UiProtocol.MaxStringBytes)
                throw new ArgumentException($"string is {byteCount} UTF-8 bytes; limit is {UiProtocol.MaxStringBytes}");
            WriteUInt32((uint)byteCount);
            var span = _buffer.GetSpan(byteCount);
            StrictUtf8.GetBytes(value, span);
            _buffer.Advance(byteCount);
        }

        public byte[] ToArray() => _buffer.WrittenSpan.ToArray();
    }

    private ref struct WireReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private int _position;

        public WireReader(ReadOnlySpan<byte> data)
        {
            _data = data;
            _position = 0;
        }

        private int Remaining => _data.Length - _position;

        private void Ensure(int count)
        {
            if (count < 0 || Remaining < count)
                throw Error($"truncated frame: need {count} byte(s) at offset {_position}, have {Remaining}");
        }

        public byte ReadByte()
        {
            Ensure(1);
            return _data[_position++];
        }

        public ushort ReadUInt16()
        {
            Ensure(2);
            var value = BinaryPrimitives.ReadUInt16LittleEndian(_data.Slice(_position, 2));
            _position += 2;
            return value;
        }

        public uint ReadUInt32()
        {
            Ensure(4);
            var value = BinaryPrimitives.ReadUInt32LittleEndian(_data.Slice(_position, 4));
            _position += 4;
            return value;
        }

        public int ReadInt32()
        {
            Ensure(4);
            var value = BinaryPrimitives.ReadInt32LittleEndian(_data.Slice(_position, 4));
            _position += 4;
            return value;
        }

        public long ReadInt64()
        {
            Ensure(8);
            var value = BinaryPrimitives.ReadInt64LittleEndian(_data.Slice(_position, 8));
            _position += 8;
            return value;
        }

        public string ReadString()
        {
            var length = ReadUInt32();
            if (length > (uint)UiProtocol.MaxStringBytes)
                throw Error($"string length {length} exceeds limit {UiProtocol.MaxStringBytes}");
            if (length > (uint)Remaining)
                throw Error($"truncated string: need {length} byte(s), have {Remaining}");
            var slice = _data.Slice(_position, (int)length);
            _position += (int)length;
            try
            {
                return StrictUtf8.GetString(slice);
            }
            catch (DecoderFallbackException)
            {
                throw Error("string is not valid UTF-8");
            }
        }

        public void ExpectEnd()
        {
            if (Remaining != 0)
                throw Error($"{Remaining} trailing byte(s) after frame payload");
        }
    }
}
