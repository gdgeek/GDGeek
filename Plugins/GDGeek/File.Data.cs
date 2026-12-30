using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GDGeek.FileDownload
{
    [Serializable]
    public class FileData
    {
    

        public string md5;
        public string type;
        public string url;
        public string key;
        
        public string cdn => ReplaceUrlPart(url);
        public bool isEmpty => string.IsNullOrEmpty(url);

        // Bind the request to one catalog entry even if the caller changes it
        // while a download is queued or the cache is being verified.
        public FileData Snapshot() => new FileData
        {
            key = this.key, type = this.type, url = this.url, md5 = this.md5
        };
        
        static string ReplaceUrlPart(string url)
        {
            if (url != null)
            {
                
                
                string https = url.Replace("http://", "https://" );
                
                return https.Replace(
                    "https://7dgame-public-1251022382.cos.ap-nanjing.myqcloud.com", //cos地址
                    "https://data.7dgame.com"//cdn地址
                );
            }

            return url;

            // 使用 Replace 方法替换指定部分
         
        }
        
      //  public Uri uri => new Uri(this.url);


    }



}
