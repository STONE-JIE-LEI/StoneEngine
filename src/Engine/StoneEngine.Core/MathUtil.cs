using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Core
{
    public static class MathUtil
    {
        /// <summary>角度转弧度系数（π/180）。</summary>
        public const float DegToRad = MathF.PI / 180f;

        /// <summary>弧度转角度系数（180/π）。</summary>
        public const float RadToDeg = 180f / MathF.PI;

        /// <summary>
        /// 将欧拉角（角度制，旋转顺序 Z-Y-X：先绕 Z、再 Y、最后 X）转换为四元数。
        /// </summary>
        /// <param name="eulerDeg">欧拉角（角度制），分量分别为 X/Y/Z 轴旋转。</param>
        /// <returns>对应的旋转四元数。</returns>
        public static Quaternion EulerToQuaternion(Vector3 eulerDeg)
        {
            var eulerRad = eulerDeg * MathHelper.Pi / 180f;
            return Quaternion.CreateFromYawPitchRoll(eulerRad.Y, eulerRad.X, eulerRad.Z);
        }

        /// <summary>
        /// 将四元数转换为欧拉角（角度制，顺序 Z-Y-X）。
        /// 注意：四元数到欧拉角存在万向锁歧义，结果仅保证与原始旋转等价。
        /// </summary>
        /// <param name="q">源四元数。</param>
        /// <returns>欧拉角（角度制），分量分别为 X/Y/Z 轴旋转。</returns>
        public static Vector3 QuaternionToEuler(Quaternion q)
        {
            Matrix m = Matrix.CreateFromQuaternion(q);
            float roll = MathF.Atan2(2 * (q.W * q.X + q.Y * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
            float pitch = MathF.Asin(2 * (q.W * q.Y - q.Y * q.Z));
            float yaw = MathF.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Z * q.Z + q.Y * q.Y));
            Vector3 rpy = new Vector3(roll, pitch, yaw);
            m.Decompose(out _, out q, out rpy);
            return rpy;
        }
    }
}
