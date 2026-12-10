namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 关卡槽驱动器的<b>脚本访问点</b>：宿主（Player/编辑器）在创建 <see cref="SceneDirector"/> 后登记到这里，
    /// 脚本可通过 <c>SceneDirectors.Ambient?.RequestLevel("e")</c> 切关。
    /// <para>生命周期：跟随宿主；一个进程同一时刻只有一个"当前关卡槽"（v1 单槽）。</para>
    /// </summary>
    public static class SceneDirectors
    {
        /// <summary>当前关卡槽驱动器（未配置关卡槽 = null）。</summary>
        public static SceneDirector? Ambient { get; set; }
    }
}
