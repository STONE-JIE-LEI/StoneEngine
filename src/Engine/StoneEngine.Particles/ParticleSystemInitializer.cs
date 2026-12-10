using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 粒子总系统桥接初始化器：创建 <see cref="ParticleWorld"/> 并加入 EngineGame.Components，
    /// 同时把 <see cref="ParticleTextureResolver"/> 接到本宿主的 <see cref="IResourceManager"/> 上。
    /// <para>
    /// ★ 纹理解析必须在这里接线：<see cref="ParticleEmitterData.TextureUri"/> 存的是
    /// <c>assets.json</c> 资产名（与 <c>Sprite.TextureName</c> 同源），只有宿主知道
    /// ResourceManager 是谁。此前没有任何宿主调用 <c>SetResolver</c> ⇒ 配了纹理的发射器
    /// 会静默回退软圆纹理（粒子纹理引用形同虚设）。
    /// </para>
    /// <para>解析委托是<b>惰性</b>的：首次渲染粒子时才真正查服务/加载，故与初始化顺序无关。</para>
    /// </summary>
    public sealed class ParticleSystemInitializer : IParticleSystemInitializer
    {
        /// <inheritdoc />
        public void Initialize(object game)
        {
            if (game is not EngineGame engineGame)
                throw new System.ArgumentException("game must be an EngineGame instance", nameof(game));

            engineGame.Components.Add(new ParticleWorld(engineGame));

            ParticleTextureResolver.SetResolver(uri =>
            {
                IResourceManager? resources = engineGame.GetService<IResourceManager>();
                return resources?.Load<Texture2D>(uri);
            });
        }
    }
}
