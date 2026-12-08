using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace PoFootball.Views
{
    /// <summary>
    /// Compact binary serializer for Systems_ReplayTape with quantized int16 positions/angles,
    /// GZip compression, and URL-safe Base64 encoding for shareable replay codes (?replay=...).
    /// </summary>
    internal static class Systems_ReplaySerializer
    {
        private const uint MAGIC = 0x31524650u; // "PFR1"
        private const float POSITION_SCALE = 100f;
        private const float ANGLE_SCALE = 10f;
        private const float HEIGHT_SCALE = 100f;

        internal static byte[] EncodeBinary(Systems_ReplayTape tape)
        {
            if (tape == null || tape.Count == 0)
            {
                return Array.Empty<byte>();
            }

            using (MemoryStream raw = new MemoryStream(tape.Count * (tape.PlayerCount * 6 + 7) + 16))
            using (BinaryWriter writer = new BinaryWriter(raw))
            {
                writer.Write(MAGIC);
                writer.Write((ushort)tape.Count);
                writer.Write((byte)tape.PlayerCount);

                for (int frameIndex = 0; frameIndex < tape.Count; frameIndex++)
                {
                    tape.SampleBall(frameIndex, out Vector2 ballPosition, out float ballHeight);
                    writer.Write(Quantize(ballPosition.x, POSITION_SCALE));
                    writer.Write(Quantize(ballPosition.y, POSITION_SCALE));
                    writer.Write(Quantize(ballHeight, HEIGHT_SCALE));
                    writer.Write((sbyte)tape.CarrierAt(frameIndex));

                    for (int playerIndex = 0; playerIndex < tape.PlayerCount; playerIndex++)
                    {
                        tape.SamplePlayer(frameIndex, playerIndex, out Vector2 playerPos, out float angle);
                        writer.Write(Quantize(playerPos.x, POSITION_SCALE));
                        writer.Write(Quantize(playerPos.y, POSITION_SCALE));
                        writer.Write(Quantize(angle, ANGLE_SCALE));
                    }
                }

                writer.Flush();
                byte[] uncompressed = raw.ToArray();

                using (MemoryStream compressed = new MemoryStream())
                {
                    using (GZipStream gzip = new GZipStream(compressed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                    {
                        gzip.Write(uncompressed, 0, uncompressed.Length);
                    }

                    return compressed.ToArray();
                }
            }
        }

        internal static bool TryDecodeBinary(byte[] compressedBytes, out Systems_ReplayTape tape)
        {
            tape = null;
            if (compressedBytes == null || compressedBytes.Length < 10)
            {
                return false;
            }

            try
            {
                using (MemoryStream input = new MemoryStream(compressedBytes))
                using (GZipStream gzip = new GZipStream(input, CompressionMode.Decompress))
                using (BinaryReader reader = new BinaryReader(gzip))
                {
                    uint magic = reader.ReadUInt32();
                    if (magic != MAGIC)
                    {
                        return false;
                    }

                    int frameCount = reader.ReadUInt16();
                    int playerCount = reader.ReadByte();

                    if (frameCount <= 0 || frameCount > 600 || playerCount <= 0 || playerCount > 32)
                    {
                        return false;
                    }

                    Systems_ReplayTape decoded = new Systems_ReplayTape(frameCount, playerCount);

                    for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
                    {
                        int slot = decoded.Append();
                        float ballX = reader.ReadInt16() / POSITION_SCALE;
                        float ballY = reader.ReadInt16() / POSITION_SCALE;
                        float ballH = reader.ReadInt16() / HEIGHT_SCALE;
                        int carrier = reader.ReadSByte();

                        decoded.WriteBall(slot, new Vector2(ballX, ballY), ballH);
                        decoded.WriteCarrier(slot, carrier);

                        for (int playerIndex = 0; playerIndex < playerCount; playerIndex++)
                        {
                            float playerX = reader.ReadInt16() / POSITION_SCALE;
                            float playerY = reader.ReadInt16() / POSITION_SCALE;
                            float angle = reader.ReadInt16() / ANGLE_SCALE;
                            decoded.WritePlayer(slot, playerIndex, new Vector2(playerX, playerY), angle);
                        }
                    }

                    tape = decoded;
                    return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static string EncodeShareCode(Systems_ReplayTape tape)
        {
            byte[] bytes = EncodeBinary(tape);
            if (bytes.Length == 0)
            {
                return string.Empty;
            }

            return Convert.ToBase64String(bytes)
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');
        }

        internal static bool TryDecodeShareCode(string shareCode, out Systems_ReplayTape tape)
        {
            tape = null;
            if (string.IsNullOrWhiteSpace(shareCode))
            {
                return false;
            }

            try
            {
                string padded = shareCode.Trim().Replace('-', '+').Replace('_', '/');
                int remainder = padded.Length % 4;
                if (remainder == 2)
                {
                    padded += "==";
                }
                else if (remainder == 3)
                {
                    padded += "=";
                }

                byte[] bytes = Convert.FromBase64String(padded);
                return TryDecodeBinary(bytes, out tape);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static short Quantize(float value, float scale)
        {
            float scaled = Mathf.Clamp(value * scale, short.MinValue, short.MaxValue);
            return (short)Mathf.RoundToInt(scaled);
        }
    }
}
