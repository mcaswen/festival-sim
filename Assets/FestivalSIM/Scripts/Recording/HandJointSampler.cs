using System;
using System.Collections.Generic;
using FestivalSIM.Recording.Core;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 运行时给出手部关节（XR Hands 的手部子系统在运行）时，每帧记下两只手各关节的位姿和追踪状态
    /// 列的顺序与 FrameColumns.BuildHandColumns 一致；位姿是相对 XR Origin 的追踪空间
    /// </summary>
    public sealed class HandJointSampler
    {
        // 前两列是 t 和 frame，由 GestureRecorder 写
        const int FirstHandColumn = 2;
        const int ValuesPerJoint = 8;

        readonly XRHandJointID[] _jointIds;
        readonly string[] _jointNames;
        readonly List<XRHandSubsystem> _subsystems = new List<XRHandSubsystem>();
        XRHandSubsystem _subsystem;

        public HandJointSampler()
        {
            int begin = XRHandJointID.BeginMarker.ToIndex();
            int end = XRHandJointID.EndMarker.ToIndex();
            _jointIds = new XRHandJointID[end - begin];
            _jointNames = new string[end - begin];
            for (int index = begin; index < end; index++)
            {
                XRHandJointID id = XRHandJointIDUtility.FromIndex(index);
                _jointIds[index - begin] = id;
                _jointNames[index - begin] = id.ToString();
            }
        }

        /// <summary>
        /// 找运行中的手部子系统；开始录制时调用一次，不在每帧路径上
        /// </summary>
        public bool Refresh()
        {
            _subsystem = null;
            SubsystemManager.GetSubsystems(_subsystems);
            foreach (XRHandSubsystem subsystem in _subsystems)
            {
                if (subsystem.running)
                {
                    _subsystem = subsystem;
                    break;
                }
            }

            return _subsystem != null;
        }

        public bool IsRunning => _subsystem != null && _subsystem.running;

        public string Status => IsRunning ? "running" : "no hand subsystem";

        public List<ColumnSpec> BuildColumns()
        {
            return FrameColumns.BuildHandColumns(_jointNames);
        }

        /// <summary>
        /// 写手部表的一行（t、frame 之后的列）；子系统停了时保持 NaN
        /// </summary>
        public void Sample(Span<double> row)
        {
            if (!IsRunning)
            {
                return;
            }

            int column = FirstHandColumn;
            column = SampleHand(_subsystem.leftHand, row, column);
            SampleHand(_subsystem.rightHand, row, column);
        }

        int SampleHand(XRHand hand, Span<double> row, int column)
        {
            row[column] = hand.isTracked ? 1 : 0;
            column++;
            for (int i = 0; i < _jointIds.Length; i++)
            {
                XRHandJoint joint = hand.GetJoint(_jointIds[i]);
                if (joint.TryGetPose(out Pose pose))
                {
                    row[column] = pose.position.x;
                    row[column + 1] = pose.position.y;
                    row[column + 2] = pose.position.z;
                    row[column + 3] = pose.rotation.x;
                    row[column + 4] = pose.rotation.y;
                    row[column + 5] = pose.rotation.z;
                    row[column + 6] = pose.rotation.w;
                }

                row[column + 7] = (joint.trackingState & XRHandJointTrackingState.Pose) != 0 ? 1 : 0;
                column += ValuesPerJoint;
            }

            return column;
        }
    }
}
