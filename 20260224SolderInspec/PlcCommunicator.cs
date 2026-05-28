using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace _20260224SolderInspec
{
    public class PlcCommunicator
    {
        private TcpClient _client;
        private NetworkStream _stream;
        private AppSettings _settings;

        public bool IsConnected => _client != null && _client.Connected;

        public PlcCommunicator(AppSettings settings)
        {
            _settings = settings;
        }

        // --- 接続・切断 ---
        public bool Connect()
        {
            try
            {
                if (IsConnected) return true;

                _client = new TcpClient();
                _client.ReceiveTimeout = 2000;
                _client.SendTimeout = 2000;

                _client.Connect(_settings.PlcIpAddress, _settings.PlcPort);
                _stream = _client.GetStream();
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PLC接続エラー: {ex.Message}");
                return false;
            }
        }

        public void Disconnect()
        {
            try
            {
                _stream?.Close();
                _client?.Close();
            }
            catch { }
            finally
            {
                _stream = null;
                _client = null;
            }
        }

        // --- 既存の互換性用メソッド ---
        public bool SendResult(bool isOk)
        {
            int valueToWrite = isOk ? 1 : 2;
            return WriteDevice(_settings.WriteDeviceAddress, valueToWrite);
        }

        // =================================================================
        // 【追加】Form1から呼び出される検査結果・トリガー制御用メソッド
        // =================================================================
        public bool WriteResult(int resultValue)
        {
            // D100 に結果 (1:OK, 2:NG) を書き込む
            return WriteDevice(100, resultValue);
        }

        public bool ClearTrigger()
        {
            // D101 の検査要求トリガーをクリア（0にリセット）
            return WriteDevice(101, 0);
        }

        // --- MCプロトコル: 一括読出し (0401) ---
        public int ReadDevice(int deviceAddress)
        {
            if (!IsConnected) return -1;
            try
            {
                byte[] addressBytes = BitConverter.GetBytes(deviceAddress);
                byte[] command = new byte[]
                {
                    0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00,
                    0x0C, 0x00, 0x10, 0x00, 0x01, 0x04, 0x00, 0x00,
                    addressBytes[0], addressBytes[1], 0x00, 0xA8, 0x01, 0x00
                };

                _stream.Write(command, 0, command.Length);
                byte[] response = new byte[13];
                int bytesRead = _stream.Read(response, 0, response.Length);

                if (bytesRead >= 13 && response[9] == 0x00 && response[10] == 0x00)
                {
                    return BitConverter.ToInt16(response, 11);
                }
                return -1;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"読出しエラー: {ex.Message}");
                Disconnect();
                return -1;
            }
        }

        // --- MCプロトコル: 一括書込み (1401) ---
        public bool WriteDevice(int deviceAddress, int writeValue)
        {
            if (!IsConnected) return false;
            try
            {
                byte[] addressBytes = BitConverter.GetBytes(deviceAddress);
                byte[] valueBytes = BitConverter.GetBytes((short)writeValue);

                byte[] command = new byte[]
                {
                    0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00,
                    0x0E, 0x00, 0x10, 0x00, 0x01, 0x14, 0x00, 0x00,
                    addressBytes[0], addressBytes[1], 0x00, 0xA8, 0x01, 0x00,
                    valueBytes[0], valueBytes[1]
                };

                _stream.Write(command, 0, command.Length);
                byte[] response = new byte[11];
                int bytesRead = _stream.Read(response, 0, response.Length);

                return (bytesRead >= 11 && response[9] == 0x00 && response[10] == 0x00);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"書込みエラー: {ex.Message}");
                Disconnect();
                return false;
            }
        }
    }
}