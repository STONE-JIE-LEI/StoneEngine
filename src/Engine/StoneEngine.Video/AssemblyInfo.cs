using System.Runtime.CompilerServices;

// 视频模块内部回归（ConsoleVerify）需要检查解码出的 PCM 是否包含有效声音数据。
[assembly: InternalsVisibleTo("StoneEngine.ConsoleVerify")]
