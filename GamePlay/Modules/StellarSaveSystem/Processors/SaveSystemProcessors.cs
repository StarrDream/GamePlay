using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using CompressionLevel = System.IO.Compression.CompressionLevel;

namespace GameSaveSystem
{
    #region 处理器基类

    public abstract class DataProcessorBase : IDataProcessor
    {
        protected IDataProcessor _next;

        public void SetNext(IDataProcessor next) => _next = next;

        public virtual byte[] Process(byte[] data)
        {
            if (data == null || data.Length == 0) return data;

            try
            {
                byte[] processed = ProcessInternal(data);
                return _next?.Process(processed) ?? processed;
            }
            catch (Exception e)
            {
                Debug.LogError($"[{GetType().Name}] 处理失败：{e.Message}");
                throw;
            }
        }

        public virtual byte[] Unprocess(byte[] data)
        {
            if (data == null || data.Length == 0) return data;

            try
            {
                byte[] unprocessed = _next?.Unprocess(data) ?? data;
                return UnprocessInternal(unprocessed);
            }
            catch (Exception e)
            {
                Debug.LogError($"[{GetType().Name}] 反处理失败：{e.Message}");
                throw;
            }
        }

        protected abstract byte[] ProcessInternal(byte[] data);
        protected abstract byte[] UnprocessInternal(byte[] data);
    }

    #endregion

    #region 压缩处理器

    public class CompressionProcessor : DataProcessorBase
    {
        private readonly CompressionLevel _compressionLevel;
        private readonly int _minSizeToCompress;

        public CompressionProcessor(CompressionLevel level = CompressionLevel.Optimal, int minSizeToCompress = 1024)
        {
            _compressionLevel = level;
            _minSizeToCompress = minSizeToCompress;
        }

        protected override byte[] ProcessInternal(byte[] data)
        {
            if (data.Length < _minSizeToCompress) return data;

            try
            {
                using (var outputStream = new MemoryStream())
                {
                    using (var gzipStream = new GZipStream(outputStream, _compressionLevel))
                    {
                        gzipStream.Write(data, 0, data.Length);
                    }

                    byte[] compressed = outputStream.ToArray();
                    return compressed.Length >= data.Length ? data : compressed;
                }
            }
            catch (Exception e)
            {
                throw new SaveSystemException("数据压缩失败", e);
            }
        }

        protected override byte[] UnprocessInternal(byte[] data)
        {
            try
            {
                if (data.Length < 2 || data[0] != 0x1F || data[1] != 0x8B) return data;

                using (var inputStream = new MemoryStream(data))
                using (var gzipStream = new GZipStream(inputStream, CompressionMode.Decompress))
                using (var outputStream = new MemoryStream())
                {
                    gzipStream.CopyTo(outputStream);
                    return outputStream.ToArray();
                }
            }
            catch (Exception e)
            {
                throw new SaveSystemException("数据解压失败", e);
            }
        }
    }

    #endregion

    #region 加密处理器

    public class EncryptionProcessor : DataProcessorBase
    {
        private readonly byte[] _key;
        private readonly int _keySize;

        public EncryptionProcessor(string password, int keySize = 256)
        {
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("密码不能为空");
            if (keySize != 128 && keySize != 192 && keySize != 256)
                throw new ArgumentException("密钥长度必须为 128/192/256 位");

            _keySize = keySize;

            using (var deriveBytes =
                   new Rfc2898DeriveBytes(password, Encoding.UTF8.GetBytes("GameSaveSystem_Salt_v3"), 10000))
            {
                _key = deriveBytes.GetBytes(keySize / 8);
            }
        }

        protected override byte[] ProcessInternal(byte[] data)
        {
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.KeySize = _keySize;
                    aes.Key = _key;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.GenerateIV();

                    using (var encryptor = aes.CreateEncryptor())
                    using (var outputStream = new MemoryStream())
                    {
                        byte[] ivLength = BitConverter.GetBytes(aes.IV.Length);
                        outputStream.Write(ivLength, 0, ivLength.Length);
                        outputStream.Write(aes.IV, 0, aes.IV.Length);

                        using (var cryptoStream = new CryptoStream(outputStream, encryptor, CryptoStreamMode.Write))
                        {
                            cryptoStream.Write(data, 0, data.Length);
                            cryptoStream.FlushFinalBlock();
                        }

                        return outputStream.ToArray();
                    }
                }
            }
            catch (Exception e)
            {
                throw new SaveSystemException("数据加密失败", e);
            }
        }

        protected override byte[] UnprocessInternal(byte[] data)
        {
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.KeySize = _keySize;
                    aes.Key = _key;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;

                    using (var inputStream = new MemoryStream(data))
                    {
                        byte[] ivLengthBytes = new byte[4];
                        inputStream.Read(ivLengthBytes, 0, 4);
                        int ivLength = BitConverter.ToInt32(ivLengthBytes, 0);

                        byte[] iv = new byte[ivLength];
                        inputStream.Read(iv, 0, ivLength);
                        aes.IV = iv;

                        using (var decryptor = aes.CreateDecryptor())
                        using (var cryptoStream = new CryptoStream(inputStream, decryptor, CryptoStreamMode.Read))
                        using (var outputStream = new MemoryStream())
                        {
                            cryptoStream.CopyTo(outputStream);
                            return outputStream.ToArray();
                        }
                    }
                }
            }
            catch (CryptographicException e)
            {
                throw new ValidationException("数据解密失败，密码可能错误", e);
            }
            catch (Exception e)
            {
                throw new SaveSystemException("数据解密失败", e);
            }
        }
    }

    #endregion

    #region 校验处理器

    public class ValidationProcessor : DataProcessorBase
    {
        private readonly HashAlgorithmType _algorithmType;
        private readonly bool _strictMode;

        public enum HashAlgorithmType
        {
            SHA256,
            SHA512,
            MD5
        }

        public ValidationProcessor(HashAlgorithmType algorithmType = HashAlgorithmType.SHA256, bool strictMode = true)
        {
            _algorithmType = algorithmType;
            _strictMode = strictMode;
        }

        protected override byte[] ProcessInternal(byte[] data)
        {
            try
            {
                byte[] hash = ComputeHash(data);
                byte[] result = new byte[data.Length + hash.Length];

                Array.Copy(data, 0, result, 0, data.Length);
                Array.Copy(hash, 0, result, data.Length, hash.Length);

                return result;
            }
            catch (Exception e)
            {
                throw new SaveSystemException("计算校验和失败", e);
            }
        }

        protected override byte[] UnprocessInternal(byte[] data)
        {
            try
            {
                int hashSize = GetHashSize();

                if (data.Length < hashSize)
                {
                    string error = $"数据长度不足（需要至少 {hashSize} 字节，实际 {data.Length} 字节）";
                    if (_strictMode) throw new ValidationException(error);
                    return data;
                }

                int dataLength = data.Length - hashSize;
                byte[] actualData = new byte[dataLength];
                byte[] storedHash = new byte[hashSize];

                Array.Copy(data, 0, actualData, 0, dataLength);
                Array.Copy(data, dataLength, storedHash, 0, hashSize);

                byte[] computedHash = ComputeHash(actualData);
                bool isValid = true;

                for (int i = 0; i < hashSize; i++)
                {
                    if (storedHash[i] != computedHash[i])
                    {
                        isValid = false;
                        break;
                    }
                }

                if (!isValid)
                {
                    string error = "校验失败！数据可能已损坏或被篡改";
                    if (_strictMode) throw new ValidationException(error);
                }

                return actualData;
            }
            catch (ValidationException)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new SaveSystemException("数据校验失败", e);
            }
        }

        private byte[] ComputeHash(byte[] data)
        {
            HashAlgorithm algorithm = _algorithmType switch
            {
                HashAlgorithmType.SHA256 => SHA256.Create(),
                HashAlgorithmType.SHA512 => SHA512.Create(),
                HashAlgorithmType.MD5 => MD5.Create(),
                _ => SHA256.Create()
            };

            using (algorithm)
            {
                return algorithm.ComputeHash(data);
            }
        }

        private int GetHashSize()
        {
            return _algorithmType switch
            {
                HashAlgorithmType.SHA256 => 32,
                HashAlgorithmType.SHA512 => 64,
                HashAlgorithmType.MD5 => 16,
                _ => 32
            };
        }
    }

    #endregion

    #region 处理器链构建器

    public class ProcessorChainBuilder
    {
        private IDataProcessor _first;
        private IDataProcessor _last;

        public ProcessorChainBuilder AddValidation(
            ValidationProcessor.HashAlgorithmType algorithm = ValidationProcessor.HashAlgorithmType.SHA256,
            bool strictMode = true)
        {
            return AddProcessor(new ValidationProcessor(algorithm, strictMode));
        }

        public ProcessorChainBuilder AddEncryption(string password, int keySize = 256)
        {
            return AddProcessor(new EncryptionProcessor(password, keySize));
        }

        public ProcessorChainBuilder AddCompression(CompressionLevel level = CompressionLevel.Optimal,
            int minSize = 1024)
        {
            return AddProcessor(new CompressionProcessor(level, minSize));
        }

        public ProcessorChainBuilder AddCustom(IDataProcessor processor)
        {
            return AddProcessor(processor);
        }

        public IDataProcessor Build() => _first;

        private ProcessorChainBuilder AddProcessor(IDataProcessor processor)
        {
            if (_first == null)
            {
                _first = processor;
                _last = processor;
            }
            else
            {
                _last.SetNext(processor);
                _last = processor;
            }

            return this;
        }
    }

    #endregion
}