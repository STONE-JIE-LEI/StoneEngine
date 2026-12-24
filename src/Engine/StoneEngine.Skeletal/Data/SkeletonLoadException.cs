using System;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// .skel / .skatlas 加载错误（冻结错误码见 25A §8）。所有错误必须带来源文件与 JSON 路径（或 file:line）。
    /// </summary>
    public sealed class SkeletonLoadException : Exception
    {
        /// <summary>冻结错误码，如 BAD_FORMAT / UNKNOWN_FIELD / P2_NOT_SUPPORTED / REF_NOT_FOUND。</summary>
        public string Code { get; }
        /// <summary>来源文件名（内存解析时为传入的 file；缺省 &lt;memory&gt;）。</summary>
        public string File { get; }
        /// <summary>JSON 路径（如 bones[1].foo）或 .skatlas 的 file:line。</summary>
        public string Path { get; }

        public SkeletonLoadException(string code, string file, string path, string message)
            : base("[" + code + "] " + file + ": " + path + ": " + message)
        {
            Code = code;
            File = file;
            Path = path;
        }
    }
}
