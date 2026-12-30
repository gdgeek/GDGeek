using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace GDGeek.FileDownload
{
    public partial class LocalFile : GDGeek.Singleton<LocalFile>
    {
        [SerializeField]

        private bool _usingLocalFile = false;
        private string persistentDataPath { get; set; }

        private string streamingAssetsPath { get; set; }


        protected override void Awake()
        {
            base.Awake();
            persistentDataPath = Application.persistentDataPath;
            streamingAssetsPath = Application.streamingAssetsPath;
        }


        private string getStreamingAssetsPath(string fileName)
        {
            string name = Path.GetFileName(fileName);
            string path = Path.Combine(streamingAssetsPath, "C", name);
            return path;
        }
        private string getPersistentDataPath(string fileName)
        {
            string name = Path.GetFileName(fileName);
            string path = Path.Combine(persistentDataPath, "Cache", name);
            return path;
        }

        private string getPathFile(string fileName)
        {
            if (_usingLocalFile && existsStreamingAssets(fileName))
            {
                return getStreamingAssetsPath(fileName);
            }
            return getPersistentDataPath(fileName);
        }



        private bool existsStreamingAssets(string fileName)
            => System.IO.File.Exists(getStreamingAssetsPath(fileName));

        private bool existsPersistentData(string fileName)
        {
            return System.IO.File.Exists(getPersistentDataPath(fileName));
        }


        public bool exists(string fileName)
        {
            if (_usingLocalFile && existsStreamingAssets(fileName))
            {
                return true;
            }
            else if (existsPersistentData(fileName))
            {
                return true;
            }
            return false;
        }

        public bool exists(string fileName, string md5) => VerifiedPath(fileName, md5) != null;

        // Return the path actually verified. A stale bundled copy must not shadow a valid download.
        internal string VerifiedPath(string fileName, string md5)
        {
            if (string.IsNullOrEmpty(md5)) return null;
            if (_usingLocalFile && existsStreamingAssets(fileName) &&
                string.Equals(BuildFileMd5(getStreamingAssetsPath(fileName)), md5, StringComparison.OrdinalIgnoreCase))
                return getStreamingAssetsPath(fileName);
            if (existsPersistentData(fileName) &&
                string.Equals(BuildFileMd5(getPersistentDataPath(fileName)), md5, StringComparison.OrdinalIgnoreCase))
                return getPersistentDataPath(fileName);
            return null;
        }

        public static bool MatchesChecksum(byte[] data, string checksum)
        {
            // Some older descriptors omit the hash or carry a non-MD5 version token.
            if (!IsMd5(checksum))
                return true;
            return string.Equals(ComputeMd5(data), checksum, StringComparison.OrdinalIgnoreCase);
        }

        internal static string ComputeMd5(byte[] data)
        {
            using var md5 = MD5.Create();
            return FormatMD5(md5.ComputeHash(data));
        }

        private static string FormatMD5(Byte[] data)
            => System.BitConverter.ToString(data).Replace("-", "").ToLower();//将byte[]装换成字符串

        private static String BuildFileMd5(String path)
        {

            try
            {
                using (var fileStream = System.IO.File.OpenRead(path))//!!!!!!!!!
                {
                    using var md5 = MD5.Create();
                    var fileMD5Bytes = md5.ComputeHash(fileStream);//计算指定Stream 对象的哈希值                                     
                    String filemd5 = FormatMD5(fileMD5Bytes);
                    return filemd5;
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError(ex.Message);
            }

            return null;
        }

        public FileStream read(string fileName)
        {
            var stream = System.IO.File.OpenRead(getPathFile(fileName));
            return stream;
        }


        public void delete(string fileName)
        {
            if (existsPersistentData(fileName))
            {
                System.IO.File.Delete(getPersistentDataPath(fileName));
            }

        }
        public FileStream write(string fileName)
        {
            string path = getPersistentDataPath(fileName);

            string directory = Path.GetDirectoryName(path);
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
            return System.IO.File.OpenWrite(path);
        }
        public string getPath(string key)
        {
            return Path.Combine(Application.persistentDataPath, "Cache", key);
        }

        public void write(string key, byte[] data)
        {
            string path = getPath(key);
            string directory = Path.GetDirectoryName(path);
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllBytes(path, data);
        }
    }

}
