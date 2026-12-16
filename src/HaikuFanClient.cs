using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using Crestron.SimplSharp;

namespace HaikuSimplSharp
{
    public delegate void ConnectionStateHandler(ushort isConnected);
    public delegate void FanStateHandler(
        ushort fanOn,
        ushort fanAuto,
        ushort fanSpeed,
        ushort whooshOn,
        ushort reverseOn,
        ushort lightOn,
        ushort lightAuto,
        ushort lightLevel,
        ushort occupied);

    public class HaikuFanClient : IDisposable
    {
        private const int FanPort = 31415;
        private const byte SlipEnd = 0xC0;
        private const byte SlipEsc = 0xDB;
        private const byte SlipEscEnd = 0xDC;
        private const byte SlipEscEsc = 0xDD;

        // OffOnAuto enum values
        private const int ModeOff = 0;
        private const int ModeOn = 1;
        private const int ModeAuto = 2;

        private TcpClient _client;
        private NetworkStream _stream;
        private Thread _receiveThread;
        private volatile bool _running;
        private readonly object _sendLock = new object();

        // Cached state for partial updates
        private ushort _fanOn;
        private ushort _fanAuto;
        private ushort _fanSpeed;
        private ushort _whooshOn;
        private ushort _reverseOn;
        private ushort _lightOn;
        private ushort _lightAuto;
        private ushort _lightLevel;
        private bool _fanOccupied;
        private bool _lightOccupied;
        private string _fanName = "";
        private string _lastSentFanName = null;
        private bool _hasLight;
        private bool _hasUplight;
        private int _lastSentHasLight = -1;

       
        // Last values sent to SIMPL+ so unchanged packets don't flood the bus
        private int _lastSentFanOn = -1;
        private int _lastSentFanAuto = -1;
        private int _lastSentFanSpeed = -1;
        private int _lastSentWhooshOn = -1;
        private int _lastSentReverseOn = -1;
        private int _lastSentLightOn = -1;
        private int _lastSentLightAuto = -1;
        private int _lastSentLightLevel = -1;
        private int _lastSentOccupied = -1;

        private void ResetLastSentCache()
        {
            _lastSentFanOn = _lastSentFanAuto = _lastSentFanSpeed = -1;
            _lastSentWhooshOn = _lastSentReverseOn = -1;
            _lastSentLightOn = _lastSentLightAuto = _lastSentLightLevel = -1;
            _lastSentOccupied = -1;
            _lastSentFanName = null;
            _lastSentHasLight = -1;
        }

        public string IpAddress { get; set; }
        public FanNameHandler OnNameUpdated { get; set; }
        public ConnectionStateHandler OnConnectionChanged { get; set; }
        public FanCapabilitiesHandler OnCapabilitiesUpdated { get; set; }
        public FanStateHandler OnStateUpdated { get; set; }
        public delegate void FanNameHandler(SimplSharpString fanName);
        public delegate void FanCapabilitiesHandler(ushort hasLight);
        public HaikuFanClient() { }

        public void Connect()
        {
            if (_running || string.IsNullOrEmpty(IpAddress)) return;

            _running = true;
            _receiveThread = new Thread(ReceiveLoop) { IsBackground = true };
            _receiveThread.Start();
        }

        public void Disconnect()
        {
            _running = false;
            try { _stream?.Close(); } catch { }
            try { _client?.Close(); } catch { }
            ResetLastSentCache();
            OnConnectionChanged?.Invoke(0);
        }

        // --- Public Control Methods Called from SIMPL+ ---

        public void PollState()
        {
            // Query { PropertyQuery (1) = All (0) }
            byte[] query = EncodeVarintField(1, 0);
            // Root2 { Query (3) } -> Root { Root2 (2) }
            byte[] root2 = EncodeLengthDelimited(3, query);
            byte[] root = EncodeLengthDelimited(2, root2);
            SendSlipFrame(root);
        }

        public void SetFanPower(ushort on)
        {
            SendPropertiesCommit(EncodeVarintField(43, (on > 0) ? ModeOn : ModeOff));
        }

        public void SetFanAuto()
        {
            SendPropertiesCommit(EncodeVarintField(43, ModeAuto));
        }

        public void SetFanSpeed(ushort speed)
        {
            int clamped = Math.Min(7, (int)speed);
            using (var ms = new MemoryStream())
            {
                WriteVarintField(ms, 43, (clamped > 0) ? ModeOn : ModeOff);
                WriteVarintField(ms, 46, clamped);
                SendPropertiesCommit(ms.ToArray());
            }
        }

        public void SetWhoosh(ushort on)
        {
            SendPropertiesCommit(EncodeVarintField(58, (on > 0) ? 1 : 0));
        }

        public void SetReverse(ushort reverse)
        {
            SendPropertiesCommit(EncodeVarintField(44, (reverse > 0) ? 1 : 0));
        }

        public void SetLightPower(ushort on)
        {
            SendPropertiesCommit(EncodeVarintField(68, (on > 0) ? ModeOn : ModeOff));
        }

        public void SetLightAuto()
        {
            SendPropertiesCommit(EncodeVarintField(68, ModeAuto));
        }

        public void SetLightLevel(ushort level)
        {
            int clamped = Math.Min(100, (int)level);
            using (var ms = new MemoryStream())
            {
                WriteVarintField(ms, 68, (clamped > 0) ? ModeOn : ModeOff);
                WriteVarintField(ms, 69, clamped);
                SendPropertiesCommit(ms.ToArray());
            }
        }

        private void SendPropertiesCommit(byte[] propsBytes)
        {
            // Commit { Properties (3) } -> Root2 { Commit (2) } -> Root { Root2 (2) }
            byte[] commit = EncodeLengthDelimited(3, propsBytes);
            byte[] root2 = EncodeLengthDelimited(2, commit);
            byte[] root = EncodeLengthDelimited(2, root2);
            SendSlipFrame(root);
        }

        // --- Socket Receive & SLIP Framing ---

        private void ReceiveLoop()
        {
            var frameBuffer = new List<byte>(512);
            bool escaped = false;

            while (_running)
            {
                ResetLastSentCache();
                try
                {
                    _client = new TcpClient();
                    _client.Connect(IpAddress, FanPort);
                    _stream = _client.GetStream();
                    OnConnectionChanged?.Invoke(1);

                    PollState();

                    var readBuf = new byte[1024];
                    while (_running && _client.Connected)
                    {
                        int bytesRead = _stream.Read(readBuf, 0, readBuf.Length);
                        if (bytesRead <= 0) break;

                        for (int i = 0; i < bytesRead; i++)
                        {
                            byte b = readBuf[i];
                            if (b == SlipEnd)
                            {
                                if (frameBuffer.Count > 0)
                                {
                                    ParseRoot(frameBuffer.ToArray());
                                    frameBuffer.Clear();
                                }
                                escaped = false;
                            }
                            else if (escaped)
                            {
                                if (b == SlipEscEnd) frameBuffer.Add(SlipEnd);
                                else if (b == SlipEscEsc) frameBuffer.Add(SlipEsc);
                                escaped = false;
                            }
                            else if (b == SlipEsc)
                            {
                                escaped = true;
                            }
                            else
                            {
                                frameBuffer.Add(b);
                            }
                        }
                    }
                }
                catch
                {
                    // Socket dropped or fan unreachable
                }

                OnConnectionChanged?.Invoke(0);
                frameBuffer.Clear();
                escaped = false;

                if (_running)
                {
                    Thread.Sleep(5000);
                }
            }
        }

        private void SendSlipFrame(byte[] raw)
        {
            if (_stream == null || !_client.Connected) return;

            var slipPacket = new MemoryStream(raw.Length + 16);
            slipPacket.WriteByte(SlipEnd);
            foreach (byte b in raw)
            {
                if (b == SlipEnd)
                {
                    slipPacket.WriteByte(SlipEsc);
                    slipPacket.WriteByte(SlipEscEnd);
                }
                else if (b == SlipEsc)
                {
                    slipPacket.WriteByte(SlipEsc);
                    slipPacket.WriteByte(SlipEscEsc);
                }
                else
                {
                    slipPacket.WriteByte(b);
                }
            }
            slipPacket.WriteByte(SlipEnd);

            byte[] outBytes = slipPacket.ToArray();
            lock (_sendLock)
            {
                try
                {
                    _stream.Write(outBytes, 0, outBytes.Length);
                    _stream.Flush();
                }
                catch { }
            }
        }

        // --- Zero-Dependency Protobuf Wire Decoder ---

        private void ParseRoot(byte[] data)
        {
            int pos = 0;
            while (pos < data.Length)
            {
                if (!ReadTag(data, ref pos, out int field, out int wireType)) return;
                if (field == 2 && wireType == 2)
                {
                    byte[] root2 = ReadBytes(data, ref pos);
                    if (root2 != null) ParseRoot2(root2);
                }
                else if (!SkipField(data, ref pos, wireType)) return;
            }
        }

        private void ParseRoot2(byte[] data)
        {
            int pos = 0;
            while (pos < data.Length)
            {
                if (!ReadTag(data, ref pos, out int field, out int wireType)) return;
                if (field == 2 && wireType == 2) // Commit
                {
                    byte[] commit = ReadBytes(data, ref pos);
                    if (commit != null) ParseCommit(commit);
                }
                else if (field == 4 && wireType == 2) // QueryResult
                {
                    byte[] qr = ReadBytes(data, ref pos);
                    if (qr != null) ParseQueryResult(qr);
                }
                else if (!SkipField(data, ref pos, wireType)) return;
            }
        }

        private void ParseCommit(byte[] data)
        {
            int pos = 0;
            while (pos < data.Length)
            {
                if (!ReadTag(data, ref pos, out int field, out int wireType)) return;
                if (field == 3 && wireType == 2) // Properties
                {
                    byte[] props = ReadBytes(data, ref pos);
                    if (props != null) ParseProperties(props);
                }
                else if (!SkipField(data, ref pos, wireType)) return;
            }
        }

        private void ParseQueryResult(byte[] data)
        {
            int pos = 0;
            while (pos < data.Length)
            {
                if (!ReadTag(data, ref pos, out int field, out int wireType)) return;
                if (field == 2 && wireType == 2) // Repeated Properties
                {
                    byte[] props = ReadBytes(data, ref pos);
                    if (props != null) ParseProperties(props);
                }
                else if (!SkipField(data, ref pos, wireType)) return;
            }
        }

        private void ParseProperties(byte[] data)
        {
            int pos = 0;
            bool updated = false;

            while (pos < data.Length)
            {
                if (!ReadTag(data, ref pos, out int field, out int wireType)) break;

                if (wireType == 0)
                {
                    if (!ReadVarint(data, ref pos, out ulong val)) break;
                    switch (field)
                    {
                        case 43: // FanMode
                            _fanOn = (ushort)((int)val != ModeOff ? 1 : 0);
                            _fanAuto = (ushort)((int)val == ModeAuto ? 1 : 0);
                            updated = true;
                            break;
                        case 44: // ReverseEnable
                            _reverseOn = (ushort)(val != 0 ? 1 : 0);
                            updated = true;
                            break;
                        case 46: // Speed
                            _fanSpeed = (ushort)val;
                            updated = true;
                            break;
                        case 58: // WhooshEnable
                            _whooshOn = (ushort)(val != 0 ? 1 : 0);
                            updated = true;
                            break;
                        case 66: // FanOccupancyDetected
                            _fanOccupied = (val != 0);
                            updated = true;
                            break;
                        case 68: // LightMode
                            _lightOn = (ushort)((int)val != ModeOff ? 1 : 0);
                            _lightAuto = (ushort)((int)val == ModeAuto ? 1 : 0);
                            updated = true;
                            break;
                        case 69: // LightBrightnessPercent
                            _lightLevel = (ushort)val;
                            updated = true;
                            break;
                        case 85: // LightOccupancyDetected
                            _lightOccupied = (val != 0);
                            updated = true;
                            break;
                    }
                }
                else if (field == 1 && wireType == 2) // Name (UTF-8 string)
                {
                    byte[] nameBytes = ReadBytes(data, ref pos);
                    if (nameBytes != null)
                    {
                        _fanName = System.Text.Encoding.UTF8.GetString(nameBytes);
                        if (_fanName != _lastSentFanName)
                        {
                            _lastSentFanName = _fanName;
                            OnNameUpdated?.Invoke(new SimplSharpString(_fanName));
                        }
                    }
                }
                else if (field == 17 && wireType == 2) // Capabilities
                {
                    byte[] capBytes = ReadBytes(data, ref pos);
                    if (capBytes != null) ParseCapabilities(capBytes);
                }
                else if (!SkipField(data, ref pos, wireType))
                {
                    break;
                }
            }

            if (updated)
            {
                ushort occupied = (ushort)((_fanOccupied || _lightOccupied) ? 1 : 0);

                if (_fanOn != _lastSentFanOn ||
                    _fanAuto != _lastSentFanAuto ||
                    _fanSpeed != _lastSentFanSpeed ||
                    _whooshOn != _lastSentWhooshOn ||
                    _reverseOn != _lastSentReverseOn ||
                    _lightOn != _lastSentLightOn ||
                    _lightAuto != _lastSentLightAuto ||
                    _lightLevel != _lastSentLightLevel ||
                    occupied != _lastSentOccupied)
                {
                    _lastSentFanOn = _fanOn;
                    _lastSentFanAuto = _fanAuto;
                    _lastSentFanSpeed = _fanSpeed;
                    _lastSentWhooshOn = _whooshOn;
                    _lastSentReverseOn = _reverseOn;
                    _lastSentLightOn = _lightOn;
                    _lastSentLightAuto = _lightAuto;
                    _lastSentLightLevel = _lightLevel;
                    _lastSentOccupied = occupied;

                    OnStateUpdated?.Invoke(
                        _fanOn, _fanAuto, _fanSpeed, _whooshOn, _reverseOn,
                        _lightOn, _lightAuto, _lightLevel, occupied);
                }
            }
        }

        private void ParseCapabilities(byte[] data)
        {
            int pos = 0;
            bool updated = false;

            while (pos < data.Length)
            {
                if (!ReadTag(data, ref pos, out int field, out int wireType)) break;

                if (wireType == 0)
                {
                    if (!ReadVarint(data, ref pos, out ulong val)) break;
                    if (field == 4) // has_light (downlight)
                    {
                        _hasLight = (val != 0);
                        updated = true;
                    }
                    else if (field == 6) // has_uplight (Haiku H/I Series)
                    {
                        _hasUplight = (val != 0);
                        updated = true;
                    }
                }
                else if (!SkipField(data, ref pos, wireType))
                {
                    break;
                }
            }

            if (updated)
            {
                ushort hasAnyLight = (ushort)((_hasLight || _hasUplight) ? 1 : 0);
                if (hasAnyLight != _lastSentHasLight)
                {
                    _lastSentHasLight = hasAnyLight;
                    OnCapabilitiesUpdated?.Invoke(hasAnyLight);
                }
            }
        }
        // --- Protobuf Wire Primitives ---

        private static byte[] EncodeVarintField(int fieldNumber, int value)
        {
            using (var ms = new MemoryStream())
            {
                WriteVarintField(ms, fieldNumber, value);
                return ms.ToArray();
            }
        }

        private static void WriteVarintField(Stream s, int fieldNumber, int value)
        {
            WriteVarint(s, (ulong)((fieldNumber << 3) | 0));
            WriteVarint(s, (ulong)(uint)value);
        }

        private static byte[] EncodeLengthDelimited(int fieldNumber, byte[] payload)
        {
            using (var ms = new MemoryStream(payload.Length + 8))
            {
                WriteVarint(ms, (ulong)((fieldNumber << 3) | 2));
                WriteVarint(ms, (ulong)payload.Length);
                ms.Write(payload, 0, payload.Length);
                return ms.ToArray();
            }
        }

        private static void WriteVarint(Stream s, ulong value)
        {
            while (value >= 0x80)
            {
                s.WriteByte((byte)((value & 0x7F) | 0x80));
                value >>= 7;
            }
            s.WriteByte((byte)value);
        }

        private static bool ReadTag(byte[] data, ref int pos, out int fieldNumber, out int wireType)
        {
            fieldNumber = 0;
            wireType = 0;
            if (!ReadVarint(data, ref pos, out ulong tag)) return false;
            fieldNumber = (int)(tag >> 3);
            wireType = (int)(tag & 0x07);
            return fieldNumber > 0;
        }

        private static bool ReadVarint(byte[] data, ref int pos, out ulong result)
        {
            result = 0;
            int shift = 0;
            while (pos < data.Length)
            {
                byte b = data[pos++];
                result |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return true;
                shift += 7;
                if (shift >= 64) return false;
            }
            return false;
        }

        private static byte[] ReadBytes(byte[] data, ref int pos)
        {
            if (!ReadVarint(data, ref pos, out ulong len)) return null;
            int count = (int)len;
            if (count < 0 || pos + count > data.Length) return null;
            var slice = new byte[count];
            Buffer.BlockCopy(data, pos, slice, 0, count);
            pos += count;
            return slice;
        }

        private static bool SkipField(byte[] data, ref int pos, int wireType)
        {
            switch (wireType)
            {
                case 0: return ReadVarint(data, ref pos, out _);
                case 1: pos += 8; return pos <= data.Length;
                case 2:
                    if (!ReadVarint(data, ref pos, out ulong len)) return false;
                    pos += (int)len;
                    return pos <= data.Length;
                case 5: pos += 4; return pos <= data.Length;
                default: return false;
            }
        }

        public void Dispose()
        {
            Disconnect();
        }
    }
}