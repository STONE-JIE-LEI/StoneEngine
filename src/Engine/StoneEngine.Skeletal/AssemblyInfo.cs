using System.Runtime.CompilerServices;

// P0 内部回归（ConsoleVerify 的 SKEL 段）需要读取占位资产与组件内部状态。
[assembly: InternalsVisibleTo("StoneEngine.ConsoleVerify")]
