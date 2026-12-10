using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine
{
    /// <summary>
    /// <see cref="GameServiceContainer"/> 的便捷扩展：覆盖式注册、按类型/实例查询存在性。
    /// </summary>
    public static class GameServiceContainerExpansion
    {
        /// <summary>覆盖式注册服务（先移除同类型旧服务再添加）。</summary>
        /// <typeparam name="Type">服务类型。</typeparam>
        /// <param name="serviceContainer">服务容器。</param>
        /// <param name="service">服务实例。</param>
        public static void SetService<Type>(this GameServiceContainer serviceContainer, Type service)
        {
            serviceContainer.RemoveService(typeof(Type));
            serviceContainer.AddService(typeof(Type), service);
        }

        /// <summary>覆盖式注册服务（按 <paramref name="type"/> 键）。</summary>
        /// <param name="serviceContainer">服务容器。</param>
        /// <param name="type">服务类型键。</param>
        /// <param name="service">服务实例。</param>
        public static void SetService(this GameServiceContainer serviceContainer, Type type, object service)
        {
            serviceContainer.RemoveService(type);
            serviceContainer.AddService(type, service);
        }

        /// <summary>是否已注册指定类型服务。</summary>
        /// <typeparam name="Type">服务类型。</typeparam>
        /// <param name="serviceContainer">服务容器。</param>
        /// <returns>已注册返回 true。</returns>
        public static bool ContainsService<Type>(this GameServiceContainer serviceContainer) where Type : class
        {
            return serviceContainer.GetService<Type>() is not null;
        }

        /// <summary>是否已注册指定类型服务。</summary>
        /// <param name="serviceContainer">服务容器。</param>
        /// <param name="type">服务类型。</param>
        /// <returns>已注册返回 true。</returns>
        public static bool ContainsService(this GameServiceContainer serviceContainer, Type type)
        {
            return serviceContainer.GetService(type) is not null;
        }

        /// <summary>是否已注册「与 <paramref name="service"/> 同类型」的服务。</summary>
        /// <param name="serviceContainer">服务容器。</param>
        /// <param name="type">服务类型。</param>
        /// <param name="service">服务实例。</param>
        /// <returns>匹配返回 true。</returns>
        public static bool ContainsService(this GameServiceContainer serviceContainer, Type type, object service)
        {
            var res = serviceContainer.GetService(type);
            return res is not null && res.GetType() == service.GetType();
        }
    }
}
