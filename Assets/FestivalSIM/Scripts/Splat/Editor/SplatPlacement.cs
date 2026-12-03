using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace FestivalSIM.Splat.EditorTools
{
    /// <summary>
    /// 从训练相机算 3DGS 场景在 Unity 里怎样摆：转正（相机的平均上方朝 +Y、平均前方朝 +Z）、缩放、把焦点放到指定位置
    /// 焦点取平均相机正前方一个小圆锥里、不透明的高斯深度的中位数；只用旋转和统一缩放，不用负缩放（负缩放是镜像）
    /// 推断：照片朝前拍的场景（如 LLFF）焦点落在被拍的东西上；绕着拍的场景不一定，到时候再看
    /// </summary>
    public static class SplatPlacement
    {
        /// <summary>
        /// 一个训练相机：位置和三个方向（右、下、前），坐标约定和场景文件相同
        /// </summary>
        public struct CameraPose
        {
            public Vector3 Position;
            public Vector3 Right;
            public Vector3 Down;
            public Vector3 Forward;
        }

        /// <summary>
        /// 全部训练相机的平均位置和平均朝向；Up 与 Forward 互相垂直
        /// </summary>
        public struct ViewFrame
        {
            public Vector3 Position;
            public Vector3 Up;
            public Vector3 Forward;
        }

        /// <summary>
        /// 物体的变换：世界坐标 = Position + Rotation * (Scale * 局部坐标)
        /// </summary>
        public struct Placement
        {
            public Quaternion Rotation;
            public float Scale;
            public Vector3 Position;
        }

        // 原版 3DGS 的 cameras.json：每个相机有 position（相机中心）和 rotation（相机到世界的 3×3 矩阵，按行写）
        static readonly Regex PositionPattern = new Regex(@"""position""\s*:\s*\[([^\]]*)\]");
        static readonly Regex RotationPattern = new Regex(@"""rotation""\s*:\s*\[\s*\[([^\]]*)\]\s*,\s*\[([^\]]*)\]\s*,\s*\[([^\]]*)\]\s*\]");

        /// <summary>
        /// 读 cameras.json；rotation 矩阵的三列依次是相机的右、下、前方向
        /// </summary>
        public static List<CameraPose> ParseCameras(string json)
        {
            MatchCollection positions = PositionPattern.Matches(json);
            MatchCollection rotations = RotationPattern.Matches(json);
            if (positions.Count == 0 || positions.Count != rotations.Count)
            {
                throw new FormatException("cameras.json 里的 position 和 rotation 对不上：" + positions.Count + " 对 " + rotations.Count);
            }

            List<CameraPose> poses = new List<CameraPose>();
            for (int i = 0; i < positions.Count; i++)
            {
                float[] row0 = ParseNumbers(rotations[i].Groups[1].Value);
                float[] row1 = ParseNumbers(rotations[i].Groups[2].Value);
                float[] row2 = ParseNumbers(rotations[i].Groups[3].Value);
                poses.Add(new CameraPose
                {
                    Position = ToVector(ParseNumbers(positions[i].Groups[1].Value)),
                    Right = new Vector3(row0[0], row1[0], row2[0]),
                    Down = new Vector3(row0[1], row1[1], row2[1]),
                    Forward = new Vector3(row0[2], row1[2], row2[2]),
                });
            }

            return poses;
        }

        /// <summary>
        /// 按导入器的逐轴符号翻转，把相机换到导入后的坐标里；axisSigns 每个分量是 1 或 -1
        /// </summary>
        public static CameraPose ConvertAxes(CameraPose pose, Vector3 axisSigns)
        {
            return new CameraPose
            {
                Position = Vector3.Scale(pose.Position, axisSigns),
                Right = Vector3.Scale(pose.Right, axisSigns),
                Down = Vector3.Scale(pose.Down, axisSigns),
                Forward = Vector3.Scale(pose.Forward, axisSigns),
            };
        }

        /// <summary>
        /// 平均位置、平均上方（相机"下"的反方向）和平均前方；前方去掉沿上方的分量
        /// </summary>
        public static ViewFrame AverageFrame(IReadOnlyList<CameraPose> poses)
        {
            if (poses.Count == 0)
            {
                throw new ArgumentException("没有相机");
            }

            Vector3 position = Vector3.zero;
            Vector3 up = Vector3.zero;
            Vector3 forward = Vector3.zero;
            foreach (CameraPose pose in poses)
            {
                position += pose.Position;
                up -= pose.Down.normalized;
                forward += pose.Forward.normalized;
            }

            up.Normalize();
            forward = Vector3.ProjectOnPlane(forward, up);
            if (forward.sqrMagnitude < 1e-12f)
            {
                throw new ArgumentException("相机的平均前方和上方重合");
            }

            return new ViewFrame
            {
                Position = position / poses.Count,
                Up = up,
                Forward = forward.normalized,
            };
        }

        /// <summary>
        /// 平均相机正前方 coneDegrees 度以内、不透明度不低于 minOpacity 的高斯，沿前方的深度的中位数
        /// </summary>
        public static float FocusDepth(IReadOnlyList<Vector3> positions, IReadOnlyList<float> opacities, ViewFrame frame, float coneDegrees, float minOpacity)
        {
            float cosLimit = Mathf.Cos(coneDegrees * Mathf.Deg2Rad);
            List<float> depths = new List<float>();
            for (int i = 0; i < positions.Count; i++)
            {
                if (opacities[i] < minOpacity)
                {
                    continue;
                }

                Vector3 offset = positions[i] - frame.Position;
                float depth = Vector3.Dot(offset, frame.Forward);
                float distance = offset.magnitude;
                if (depth <= 0f || depth < cosLimit * distance)
                {
                    continue;
                }

                depths.Add(depth);
            }

            if (depths.Count == 0)
            {
                throw new InvalidOperationException("平均相机正前方 " + coneDegrees + " 度以内没有不透明的高斯");
            }

            depths.Sort();
            return depths[depths.Count / 2];
        }

        /// <summary>
        /// 转正、按焦点深度缩放到 targetDistance 米，焦点放到 focusTarget；转正后再绕竖直轴转 facingYaw 度（0 是朝 +Z）
        /// </summary>
        public static Placement Compute(ViewFrame frame, float focusDepth, Vector3 focusTarget, float targetDistance, float facingYaw)
        {
            if (focusDepth <= 0f)
            {
                throw new ArgumentException("焦点深度要大于 0：" + focusDepth);
            }

            Quaternion rotation = Quaternion.Euler(0f, facingYaw, 0f) * Quaternion.Inverse(Quaternion.LookRotation(frame.Forward, frame.Up));
            float scale = targetDistance / focusDepth;
            Vector3 focus = frame.Position + frame.Forward * focusDepth;
            return new Placement
            {
                Rotation = rotation,
                Scale = scale,
                Position = focusTarget - rotation * (focus * scale),
            };
        }

        static float[] ParseNumbers(string text)
        {
            return text.Split(',').Select(part => float.Parse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        }

        static Vector3 ToVector(float[] numbers)
        {
            if (numbers.Length != 3)
            {
                throw new FormatException("坐标要有 3 个数，实际 " + numbers.Length + " 个");
            }

            return new Vector3(numbers[0], numbers[1], numbers[2]);
        }
    }
}
