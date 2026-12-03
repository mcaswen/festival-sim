using System.Collections.Generic;
using FestivalSIM.Build.EditorTools;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FestivalSIM.Tests.EditMode
{
    public class RenderingSetupTests
    {
        static RenderingSetup.Snapshot Good()
        {
            return new RenderingSetup.Snapshot
            {
                UsesDefaultWindowsGraphicsApis = false,
                WindowsGraphicsApis = new[] { GraphicsDeviceType.Direct3D12 },
                ColorSpace = ColorSpace.Gamma,
                GsplatFeatureTypeFound = true,
                GsplatSettingsExists = true,
                Pipelines = new List<RenderingSetup.PipelineInfo>
                {
                    new RenderingSetup.PipelineInfo { Path = "Quality.asset", MsaaSampleCount = 4 },
                },
                Renderers = new List<RenderingSetup.RendererInfo>
                {
                    new RenderingSetup.RendererInfo { Path = "Standalone.asset", GsplatFeatureCount = 1 },
                    new RenderingSetup.RendererInfo { Path = "Android.asset", GsplatFeatureCount = 1 },
                },
            };
        }

        [Test]
        public void FindProblems_GoodSnapshot_None()
        {
            Assert.That(RenderingSetup.FindProblems(Good()), Is.Empty);
        }

        [Test]
        public void FindProblems_AutomaticGraphicsApi_Reported()
        {
            RenderingSetup.Snapshot snapshot = Good();
            snapshot.UsesDefaultWindowsGraphicsApis = true;

            List<string> problems = RenderingSetup.FindProblems(snapshot);

            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0], Does.Contain("自动图形接口"));
        }

        [Test]
        public void FindProblems_Dx11OrExtraApi_Reported()
        {
            RenderingSetup.Snapshot dx11 = Good();
            dx11.WindowsGraphicsApis = new[] { GraphicsDeviceType.Direct3D11 };
            RenderingSetup.Snapshot extra = Good();
            extra.WindowsGraphicsApis = new[] { GraphicsDeviceType.Direct3D12, GraphicsDeviceType.Direct3D11 };

            Assert.That(RenderingSetup.FindProblems(dx11), Has.Count.EqualTo(1));
            Assert.That(RenderingSetup.FindProblems(extra), Has.Count.EqualTo(1));
        }

        [Test]
        public void FindProblems_LinearColorSpace_Reported()
        {
            RenderingSetup.Snapshot snapshot = Good();
            snapshot.ColorSpace = ColorSpace.Linear;

            List<string> problems = RenderingSetup.FindProblems(snapshot);

            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0], Does.Contain("色彩空间"));
        }

        [Test]
        public void FindProblems_PluginMissing_Reported()
        {
            RenderingSetup.Snapshot snapshot = Good();
            snapshot.GsplatFeatureTypeFound = false;
            snapshot.GsplatSettingsExists = false;

            Assert.That(RenderingSetup.FindProblems(snapshot), Has.Count.EqualTo(2));
        }

        [Test]
        public void FindProblems_MsaaOff_Reported()
        {
            RenderingSetup.Snapshot snapshot = Good();
            snapshot.Pipelines[0].MsaaSampleCount = 1;

            List<string> problems = RenderingSetup.FindProblems(snapshot);

            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0], Does.Contain("Quality.asset"));
        }

        [Test]
        public void FindProblems_FeatureMissingOrDuplicated_ReportedPerRenderer()
        {
            RenderingSetup.Snapshot snapshot = Good();
            snapshot.Renderers[0].GsplatFeatureCount = 0;
            snapshot.Renderers[1].GsplatFeatureCount = 2;

            List<string> problems = RenderingSetup.FindProblems(snapshot);

            Assert.That(problems.Count, Is.EqualTo(2));
            Assert.That(problems[0], Does.Contain("Standalone.asset"));
            Assert.That(problems[1], Does.Contain("Android.asset"));
        }

        [Test]
        public void FindProblems_NoPipelinesOrRenderers_Reported()
        {
            RenderingSetup.Snapshot snapshot = Good();
            snapshot.Pipelines.Clear();
            snapshot.Renderers.Clear();

            Assert.That(RenderingSetup.FindProblems(snapshot), Has.Count.EqualTo(2));
        }

        [Test]
        public void Check_CurrentProject_Passes()
        {
            Assert.That(RenderingSetup.Check(), Is.Empty);
        }

        [Test]
        public void OpenXR_CurrentProject_IsSinglePassInstanced()
        {
            Assert.That(OpenXRSetup.IsStandaloneSinglePassInstanced(), Is.True);
        }
    }
}
