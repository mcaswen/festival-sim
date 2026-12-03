using System.Collections.Generic;
using FestivalSIM.Splat.EditorTools;
using NUnit.Framework;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    public class SplatPlacementTests
    {
        const float Tolerance = 1e-4f;

        // 两个相机，第二个往右 2 个单位；rotation 按行写，三列依次是右、下、前
        const string TwoCameras =
            "[{\"id\": 0, \"img_name\": \"a\", \"width\": 4, \"height\": 3, \"position\": [0.0, 0.0, 0.0], " +
            "\"rotation\": [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]], \"fy\": 1.0, \"fx\": 1.0}, " +
            "{\"id\": 1, \"img_name\": \"b\", \"width\": 4, \"height\": 3, \"position\": [2.0, 0.0, -1e-1], " +
            "\"rotation\": [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]], \"fy\": 1.0, \"fx\": 1.0}]";

        static void AssertClose(Vector3 actual, Vector3 expected)
        {
            Assert.That(Vector3.Distance(actual, expected), Is.LessThan(Tolerance), actual + " 应为 " + expected);
        }

        static SplatPlacement.CameraPose Pose(Vector3 position, Vector3 down, Vector3 forward)
        {
            return new SplatPlacement.CameraPose
            {
                Position = position,
                Right = Vector3.Cross(down, forward),
                Down = down,
                Forward = forward,
            };
        }

        [Test]
        public void ParseCameras_ReadsPositionsAndColumns()
        {
            List<SplatPlacement.CameraPose> poses = SplatPlacement.ParseCameras(TwoCameras);

            Assert.That(poses.Count, Is.EqualTo(2));
            AssertClose(poses[1].Position, new Vector3(2f, 0f, -0.1f));
            AssertClose(poses[0].Right, Vector3.right);
            AssertClose(poses[0].Down, Vector3.up);
            AssertClose(poses[0].Forward, Vector3.forward);
        }

        [Test]
        public void ConvertAxes_FlipsYOfPositionAndDirections()
        {
            SplatPlacement.CameraPose pose = Pose(new Vector3(1f, 2f, 3f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f));

            SplatPlacement.CameraPose converted = SplatPlacement.ConvertAxes(pose, new Vector3(1f, -1f, 1f));

            AssertClose(converted.Position, new Vector3(1f, -2f, 3f));
            AssertClose(converted.Down, new Vector3(0f, -1f, 0f));
            AssertClose(converted.Forward, new Vector3(0f, 0f, 1f));
        }

        [Test]
        public void AverageFrame_UpIsOppositeOfDown_ForwardMadePerpendicular()
        {
            List<SplatPlacement.CameraPose> poses = new List<SplatPlacement.CameraPose>
            {
                Pose(new Vector3(0f, 0f, 0f), Vector3.down, new Vector3(0f, 0.2f, 1f).normalized),
                Pose(new Vector3(2f, 0f, 0f), Vector3.down, new Vector3(0f, 0.2f, 1f).normalized),
            };

            SplatPlacement.ViewFrame frame = SplatPlacement.AverageFrame(poses);

            AssertClose(frame.Position, new Vector3(1f, 0f, 0f));
            AssertClose(frame.Up, Vector3.up);
            AssertClose(frame.Forward, Vector3.forward);
        }

        [Test]
        public void FocusDepth_MedianOfOpaqueSplatsInsideCone()
        {
            SplatPlacement.ViewFrame frame = new SplatPlacement.ViewFrame { Position = Vector3.zero, Up = Vector3.up, Forward = Vector3.forward };
            List<Vector3> positions = new List<Vector3>
            {
                new Vector3(0f, 0f, 2f),
                new Vector3(0.1f, 0f, 3f),
                new Vector3(0f, 0.1f, 4f),
                new Vector3(0f, 0f, 1f),
                new Vector3(5f, 0f, 1f),
                new Vector3(0f, 0f, -3f),
            };
            List<float> opacities = new List<float> { 0.9f, 0.9f, 0.9f, 0.1f, 0.9f, 0.9f };

            float depth = SplatPlacement.FocusDepth(positions, opacities, frame, 10f, 0.5f);

            // 透明的（深度 1）、圆锥外的（偏右 5）、背后的（深度 -3）都不算，剩 2、3、4
            Assert.That(depth, Is.EqualTo(3f).Within(Tolerance));
        }

        [Test]
        public void Compute_TurnsFrameUpright_AndPutsFocusOnTarget()
        {
            // 平均前方是 +X、上方是 -Y：要绕 +Z 转 180 度、再把前方转到 +Z
            SplatPlacement.ViewFrame frame = new SplatPlacement.ViewFrame
            {
                Position = new Vector3(10f, 5f, 0f),
                Up = Vector3.down,
                Forward = Vector3.right,
            };
            Vector3 target = new Vector3(0.35f, 1.3f, 0.9f);

            SplatPlacement.Placement placement = SplatPlacement.Compute(frame, 4f, target, 0.8f, 0f);

            AssertClose(placement.Rotation * frame.Forward, Vector3.forward);
            AssertClose(placement.Rotation * frame.Up, Vector3.up);
            Assert.That(placement.Scale, Is.EqualTo(0.2f).Within(Tolerance));
            Vector3 focus = frame.Position + frame.Forward * 4f;
            AssertClose(placement.Position + placement.Rotation * (focus * placement.Scale), target);
            Vector3 camera = placement.Position + placement.Rotation * (frame.Position * placement.Scale);
            AssertClose(camera, target - new Vector3(0f, 0f, 0.8f));
        }

        [Test]
        public void Compute_FacingBehind_TurnsForwardToMinusZ()
        {
            SplatPlacement.ViewFrame frame = new SplatPlacement.ViewFrame { Position = Vector3.zero, Up = Vector3.up, Forward = Vector3.forward };
            Vector3 target = new Vector3(0f, 1.3f, -0.9f);

            SplatPlacement.Placement placement = SplatPlacement.Compute(frame, 2f, target, 0.8f, 180f);

            AssertClose(placement.Rotation * frame.Forward, Vector3.back);
            AssertClose(placement.Rotation * frame.Up, Vector3.up);
            AssertClose(placement.Position + placement.Rotation * (frame.Forward * 2f * placement.Scale), target);
        }
    }
}
