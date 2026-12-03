using System.Collections.Generic;
using FestivalSIM.Recording.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    public class FrameColumnsTests
    {
        [Test]
        public void ColumnName_JoinsRoleAndPathWithDots()
        {
            Assert.That(FrameColumns.ColumnName("right", "trackpad/y"), Is.EqualTo("right.trackpad.y"));
            Assert.That(FrameColumns.ColumnName("left", "/devicePosition/x"), Is.EqualTo("left.devicePosition.x"));
            Assert.That(FrameColumns.ColumnName("hmd", "isTracked"), Is.EqualTo("hmd.isTracked"));
        }

        [Test]
        public void SelectDeviceControls_KeepsNumericLeavesDedupesAliasesAndSorts()
        {
            List<ControlDescriptor> controls = OpenXRLikeControls();

            List<int> selected = FrameColumns.SelectDeviceControls(controls);

            Assert.That(Names(controls, selected), Is.EqualTo(new[]
            {
                "hmd.centerEyePosition.x",
                "hmd.isTracked",
                "left.devicePosition.x",
                "left.devicePosition.y",
                "left.devicePosition.z",
                "left.isTracked",
                "left.trackingState",
                "left.trigger",
                "left.triggerPressed",
                "right.trigger",
            }));
        }

        [Test]
        public void SelectDeviceControls_SameLengthAliasesKeepOrdinalSmallerPath()
        {
            List<ControlDescriptor> controls = new List<ControlDescriptor>
            {
                Leaf("left", "b/x", 0, 0, 32),
                Leaf("left", "a/x", 0, 0, 32),
            };

            Assert.That(Names(controls, FrameColumns.SelectDeviceControls(controls)), Is.EqualTo(new[] { "left.a.x" }));
        }

        [Test]
        public void SelectDeviceControls_SameNameFromDifferentStateKeepsOneColumn()
        {
            List<ControlDescriptor> controls = new List<ControlDescriptor>
            {
                Leaf("left", "trigger", 0, 0, 32),
                Leaf("left", "trigger", 8, 0, 32),
            };

            Assert.That(FrameColumns.SelectDeviceControls(controls).Count, Is.EqualTo(1));
        }

        [Test]
        public void BuildFrameColumns_PutsFixedColumnsFirst()
        {
            List<ControlDescriptor> controls = OpenXRLikeControls();
            List<int> selected = FrameColumns.SelectDeviceControls(controls);

            List<ColumnSpec> columns = FrameColumns.BuildFrameColumns(controls, selected);

            Assert.That(columns.Count, Is.EqualTo(FrameColumns.FixedFrameColumns.Count + selected.Count));
            Assert.That(columns[0].Name, Is.EqualTo(FrameColumns.Time));
            Assert.That(columns[0].Type, Is.EqualTo(ColumnValueType.Double));
            Assert.That(columns[4].Name, Is.EqualTo(FrameColumns.MicPosition));
            Assert.That(columns[FrameColumns.FixedFrameColumns.Count].Name, Is.EqualTo("hmd.centerEyePosition.x"));
            Assert.That(columns.Find(c => c.Name == "left.trackingState").Type, Is.EqualTo(ColumnValueType.Int));
        }

        [Test]
        public void BuildHandColumns_HasPoseAndTrackingPerJoint()
        {
            List<ColumnSpec> columns = FrameColumns.BuildHandColumns(new[] { "Wrist", "IndexTip" });

            Assert.That(columns.Count, Is.EqualTo(2 + 2 * (1 + 2 * 8)));
            List<string> names = columns.ConvertAll(c => c.Name);
            Assert.That(names[0], Is.EqualTo("t"));
            Assert.That(names[1], Is.EqualTo("frame"));
            Assert.That(names[2], Is.EqualTo("left.tracked"));
            Assert.That(names, Contains.Item("left.wrist.px"));
            Assert.That(names, Contains.Item("left.wrist.rw"));
            Assert.That(names, Contains.Item("right.indexTip.tracked"));
            Assert.That(columns.Find(c => c.Name == "right.indexTip.tracked").Type, Is.EqualTo(ColumnValueType.Int));
            Assert.That(columns.Find(c => c.Name == "right.indexTip.pz").Type, Is.EqualTo(ColumnValueType.Float));
        }

        /// <summary>
        /// 模仿 OpenXR 的头显和 VIVE 手柄：含复合控件、别名、非数值控件和按钮
        /// </summary>
        static List<ControlDescriptor> OpenXRLikeControls()
        {
            return new List<ControlDescriptor>
            {
                new ControlDescriptor("left", "devicePosition", false, false, ColumnValueType.Float, 0, 0, 96),
                Leaf("left", "devicePosition/x", 0, 0, 32),
                Leaf("left", "devicePosition/y", 4, 0, 32),
                Leaf("left", "devicePosition/z", 8, 0, 32),
                new ControlDescriptor("left", "devicePose", false, false, ColumnValueType.Float, 0, 0, 480),
                Leaf("left", "devicePose/position/x", 0, 0, 32),
                Leaf("left", "devicePose/position/y", 4, 0, 32),
                Leaf("left", "devicePose/position/z", 8, 0, 32),
                Leaf("left", "trigger", 20, 0, 32),
                Leaf("left", "triggerPressed", 24, 0, 1),
                new ControlDescriptor("left", "haptic", true, false, ColumnValueType.Float, 0, 0, 0),
                new ControlDescriptor("left", "trackingState", true, true, ColumnValueType.Int, 28, 0, 32),
                new ControlDescriptor("left", "devicePose/trackingState", true, true, ColumnValueType.Int, 28, 0, 32),
                Leaf("left", "isTracked", 32, 0, 1),
                Leaf("left", "devicePose/isTracked", 32, 0, 1),
                Leaf("right", "trigger", 20, 0, 32),
                Leaf("hmd", "isTracked", 40, 0, 1),
                Leaf("hmd", "centerEyePosition/x", 0, 0, 32),
            };
        }

        static ControlDescriptor Leaf(string role, string path, uint byteOffset, uint bitOffset, uint sizeInBits)
        {
            return new ControlDescriptor(role, path, true, true, ColumnValueType.Float, byteOffset, bitOffset, sizeInBits);
        }

        static List<string> Names(List<ControlDescriptor> controls, List<int> selected)
        {
            return selected.ConvertAll(index => FrameColumns.ColumnName(controls[index].Role, controls[index].Path));
        }
    }
}
