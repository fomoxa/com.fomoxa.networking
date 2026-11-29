using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Fomoxa.Networking.Objects
{
    internal readonly struct TransformItem
    {
        public TransformItem(uint objectId, byte behaviourIndex, byte generation, byte mask, byte positionAxes, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            ObjectId = objectId;
            BehaviourIndex = behaviourIndex;
            Generation = generation;
            Mask = mask;
            PositionAxes = positionAxes;
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }

        public uint ObjectId { get; }

        public byte BehaviourIndex { get; }

        public byte Generation { get; }

        public byte Mask { get; }

        public byte PositionAxes { get; }

        public Vector3 Position { get; }

        public Quaternion Rotation { get; }

        public Vector3 Scale { get; }
    }

    internal static class TransformItems
    {
        public const byte AllAxes = 0x07;
        public const int MaxIdLength = 1 + sizeof(uint);
        public const int MaxBodyLength = 5 + (3 * sizeof(float)) + sizeof(uint) + (3 * sizeof(float));
        public const int MaxLength = MaxIdLength + MaxBodyLength;

        private const byte BehaviourIndexBit = 0x08;
        private const byte GenerationBit = 0x10;
        private const byte ReservedFlags = 0xE0;
        private const byte ReservedPositionAxes = 0xC0;
        private const byte ReservedScaleFlags = 0xF8;
        private const int FloatAxesShift = 3;
        private const uint LargestIdStep = byte.MaxValue;
        private const double AxisScale = 100.0;
        private const double ComponentScale = 511.0 * 1.4142135623730951;
        private const int ComponentOffset = 511;
        private const int ComponentMax = 1022;
        private const int ComponentBits = 10;
        private const uint ComponentMask = (1u << ComponentBits) - 1;
        private const int LargestShift = 30;

        public static int IdLength(uint previousObjectId, uint objectId) =>
            IdStepOf(previousObjectId, objectId) == 0 ? MaxIdLength : 1;

        public static int WriteId(Span<byte> destination, uint previousObjectId, uint objectId)
        {
            byte step = IdStepOf(previousObjectId, objectId);
            destination[0] = step;
            if (step != 0)
            {
                return 1;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(1), objectId);
            return MaxIdLength;
        }

        public static int WriteBody(Span<byte> destination, byte behaviourIndex, byte generation, byte mask, byte positionAxes, in Vector3 position, in Quaternion rotation, in Vector3 scale)
        {
            if ((mask & ~SpawnTransform.AllBits) != 0)
            {
                throw new ArgumentException($"mask 0x{mask:X2} has bits outside position, rotation and scale", nameof(mask));
            }

            if ((mask & SpawnTransform.PositionBit) != 0 && (positionAxes & ~AllAxes) != 0)
            {
                throw new ArgumentException($"position axes 0x{positionAxes:X2} has bits outside x, y and z", nameof(positionAxes));
            }

            byte flags = mask;
            int length = 1;
            if (behaviourIndex != 0)
            {
                flags |= BehaviourIndexBit;
                destination[length++] = behaviourIndex;
            }

            if (generation != 0)
            {
                flags |= GenerationBit;
                destination[length++] = generation;
            }

            destination[0] = flags;
            int positionAxesAt = 0;
            if ((mask & SpawnTransform.PositionBit) != 0)
            {
                positionAxesAt = length++;
            }

            int scaleFlagsAt = 0;
            if ((mask & SpawnTransform.ScaleBit) != 0)
            {
                scaleFlagsAt = length++;
            }

            if ((mask & SpawnTransform.PositionBit) != 0)
            {
                byte floats = WriteVector(destination, ref length, position, positionAxes);
                destination[positionAxesAt] = (byte)(positionAxes | (floats << FloatAxesShift));
            }

            if ((mask & SpawnTransform.RotationBit) != 0)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(length), PackRotation(rotation));
                length += sizeof(uint);
            }

            if ((mask & SpawnTransform.ScaleBit) != 0)
            {
                destination[scaleFlagsAt] = WriteVector(destination, ref length, scale, AllAxes);
            }

            return length;
        }

        public static bool TryRead(ReadOnlySpan<byte> data, ref int offset, ref uint previousObjectId, out TransformItem item)
        {
            item = default;
            int position = offset;
            if (position >= data.Length)
            {
                return false;
            }

            byte step = data[position++];
            uint objectId;
            if (step != 0)
            {
                objectId = unchecked(previousObjectId + step);
            }
            else
            {
                if (data.Length - position < sizeof(uint))
                {
                    return false;
                }

                objectId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position));
                position += sizeof(uint);
            }

            if (position >= data.Length)
            {
                return false;
            }

            byte flags = data[position++];
            if ((flags & ReservedFlags) != 0)
            {
                return false;
            }

            if (!TryReadOptional(data, ref position, (flags & BehaviourIndexBit) != 0, out byte behaviourIndex)
                || !TryReadOptional(data, ref position, (flags & GenerationBit) != 0, out byte generation))
            {
                return false;
            }

            byte mask = (byte)(flags & SpawnTransform.AllBits);
            byte positionAxes = 0;
            int positionFloats = 0;
            if ((mask & SpawnTransform.PositionBit) != 0)
            {
                if (position >= data.Length)
                {
                    return false;
                }

                byte axesByte = data[position++];
                positionAxes = (byte)(axesByte & AllAxes);
                positionFloats = axesByte >> FloatAxesShift;
                if ((axesByte & ReservedPositionAxes) != 0 || (positionFloats & ~positionAxes) != 0)
                {
                    return false;
                }
            }

            byte scaleFlags = 0;
            if ((mask & SpawnTransform.ScaleBit) != 0)
            {
                if (position >= data.Length)
                {
                    return false;
                }

                scaleFlags = data[position++];
                if ((scaleFlags & ReservedScaleFlags) != 0)
                {
                    return false;
                }
            }

            Vector3 localPosition = Vector3.Zero;
            Quaternion localRotation = Quaternion.Identity;
            Vector3 localScale = Vector3.One;
            if ((mask & SpawnTransform.PositionBit) != 0
                && !TryReadVector(data, ref position, positionAxes, positionFloats, out localPosition))
            {
                return false;
            }

            if ((mask & SpawnTransform.RotationBit) != 0)
            {
                if (data.Length - position < sizeof(uint))
                {
                    return false;
                }

                localRotation = UnpackRotation(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position)));
                position += sizeof(uint);
            }

            if ((mask & SpawnTransform.ScaleBit) != 0 && !TryReadVector(data, ref position, AllAxes, scaleFlags & AllAxes, out localScale))
            {
                return false;
            }

            item = new TransformItem(objectId, behaviourIndex, generation, mask, positionAxes, localPosition, localRotation, localScale);
            previousObjectId = objectId;
            offset = position;
            return true;
        }

        public static bool IsWellFormed(ReadOnlySpan<byte> data)
        {
            int offset = 0;
            uint previousObjectId = 0;
            while (offset < data.Length)
            {
                if (!TryRead(data, ref offset, ref previousObjectId, out _))
                {
                    return false;
                }
            }

            return true;
        }

        public static Vector3 WithAxes(byte axes, in Vector3 received, in Vector3 kept) =>
            new Vector3(
                (axes & 1) != 0 ? received.X : kept.X,
                (axes & 2) != 0 ? received.Y : kept.Y,
                (axes & 4) != 0 ? received.Z : kept.Z);

        public static bool SameOnWire(float first, float second)
        {
            bool firstFits = TryQuantize(first, out short firstQuantized);
            bool secondFits = TryQuantize(second, out short secondQuantized);
            if (firstFits || secondFits)
            {
                return firstFits && secondFits && firstQuantized == secondQuantized;
            }

            return BitConverter.SingleToInt32Bits(first) == BitConverter.SingleToInt32Bits(second);
        }

        public static uint PackRotation(in Quaternion rotation)
        {
            Quaternion unit = Normalized(rotation);
            Span<float> components = stackalloc float[4] { unit.X, unit.Y, unit.Z, unit.W };
            int largest = 0;
            for (int index = 1; index < 4; index++)
            {
                if (Math.Abs(components[index]) > Math.Abs(components[largest]))
                {
                    largest = index;
                }
            }

            double sign = components[largest] < 0 ? -1.0 : 1.0;
            uint packed = (uint)largest << LargestShift;
            int shift = 2 * ComponentBits;
            for (int index = 0; index < 4; index++)
            {
                if (index == largest)
                {
                    continue;
                }

                int value = (int)Math.Round(components[index] * sign * ComponentScale) + ComponentOffset;
                packed |= (uint)Math.Min(Math.Max(value, 0), ComponentMax) << shift;
                shift -= ComponentBits;
            }

            return packed;
        }

        public static Quaternion UnpackRotation(uint packed)
        {
            int largest = (int)(packed >> LargestShift);
            Span<float> components = stackalloc float[4];
            int shift = 2 * ComponentBits;
            double sum = 0;
            for (int index = 0; index < 4; index++)
            {
                if (index == largest)
                {
                    continue;
                }

                double value = ((int)((packed >> shift) & ComponentMask) - ComponentOffset) / ComponentScale;
                components[index] = (float)value;
                sum += value * value;
                shift -= ComponentBits;
            }

            components[largest] = (float)Math.Sqrt(Math.Max(0.0, 1.0 - sum));
            return Normalized(new Quaternion(components[0], components[1], components[2], components[3]));
        }

        public static bool TryQuantize(float value, out short quantized)
        {
            quantized = 0;
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return false;
            }

            double rounded = Math.Round(value * AxisScale);
            if (Math.Abs(rounded) > short.MaxValue)
            {
                return false;
            }

            quantized = (short)rounded;
            return true;
        }

        private static Quaternion Normalized(in Quaternion rotation)
        {
            float length = rotation.Length();
            return length > 0f && !float.IsInfinity(length) && !float.IsNaN(length) ? Quaternion.Multiply(rotation, 1f / length) : Quaternion.Identity;
        }

        private static byte WriteVector(Span<byte> destination, ref int length, in Vector3 vector, byte axes)
        {
            byte floats = 0;
            if ((axes & 1) != 0 && WriteAxis(destination, ref length, vector.X))
            {
                floats |= 1;
            }

            if ((axes & 2) != 0 && WriteAxis(destination, ref length, vector.Y))
            {
                floats |= 2;
            }

            if ((axes & 4) != 0 && WriteAxis(destination, ref length, vector.Z))
            {
                floats |= 4;
            }

            return floats;
        }

        private static bool WriteAxis(Span<byte> destination, ref int length, float value)
        {
            if (TryQuantize(value, out short quantized))
            {
                BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(length), quantized);
                length += sizeof(short);
                return false;
            }

            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(length), BitConverter.SingleToInt32Bits(value));
            length += sizeof(float);
            return true;
        }

        private static bool TryReadVector(ReadOnlySpan<byte> data, ref int position, int axes, int floats, out Vector3 vector)
        {
            vector = default;
            float x = 0f;
            float y = 0f;
            float z = 0f;
            if (((axes & 1) != 0 && !TryReadAxis(data, ref position, (floats & 1) != 0, out x))
                || ((axes & 2) != 0 && !TryReadAxis(data, ref position, (floats & 2) != 0, out y))
                || ((axes & 4) != 0 && !TryReadAxis(data, ref position, (floats & 4) != 0, out z)))
            {
                return false;
            }

            vector = new Vector3(x, y, z);
            return true;
        }

        private static bool TryReadOptional(ReadOnlySpan<byte> data, ref int position, bool present, out byte value)
        {
            value = 0;
            if (!present)
            {
                return true;
            }

            if (position >= data.Length)
            {
                return false;
            }

            value = data[position++];
            return true;
        }

        private static byte IdStepOf(uint previousObjectId, uint objectId)
        {
            uint step = unchecked(objectId - previousObjectId);
            return step >= 1 && step <= LargestIdStep ? (byte)step : (byte)0;
        }

        private static bool TryReadAxis(ReadOnlySpan<byte> data, ref int position, bool isFloat, out float value)
        {
            value = 0f;
            int size = isFloat ? sizeof(float) : sizeof(short);
            if (data.Length - position < size)
            {
                return false;
            }

            value = isFloat
                ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.Slice(position)))
                : (float)(BinaryPrimitives.ReadInt16LittleEndian(data.Slice(position)) / AxisScale);
            position += size;
            return true;
        }
    }
}
