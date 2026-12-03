using System;
using System.IO;
using System.Text.RegularExpressions;
using Gsplat;
using Gsplat.Editor;
using UnityEditor;
using UnityEngine;

namespace FestivalSIM.Splat.EditorTools
{
    /// <summary>
    /// 把仓库外的 3DGS 场景文件（.ply）导进 Assets/FestivalSIM/GaussianSplats/&lt;名字&gt;/，设好插件的导入选项
    /// 训练时的相机文件 cameras.json 一起复制，场景生成工具按它摆放；这个目录不进仓库，组员之间整个文件夹传
    /// </summary>
    public static class SplatImportCommand
    {
        public const string SplatRoot = "Assets/FestivalSIM/GaussianSplats";
        public const string CamerasFileName = "cameras.json";
        public const string SourceArgument = "-splatSource";
        public const string NameArgument = "-splatName";
        public const string CamerasArgument = "-splatCameras";

        /// <summary>
        /// 3DGS 训练（原版 3DGS、ReGS）沿用 COLMAP 的坐标约定：右、下、前
        /// </summary>
        public const SourceCoordinates TrainingCoordinates = SourceCoordinates.RDF;

        static readonly Regex NamePattern = new Regex("^[A-Z][A-Za-z0-9]*$");

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Splat.EditorTools.SplatImportCommand.ImportBatch -splatSource &lt;.ply&gt; -splatName &lt;名字&gt; [-splatCameras &lt;cameras.json&gt;]
        /// 成功打印 SPLAT_IMPORT_DONE，以退出码 0 结束
        /// </summary>
        public static void ImportBatch()
        {
            int exitCode = 1;
            try
            {
                if (!TryGetArgument(SourceArgument, out string source) || !TryGetArgument(NameArgument, out string name))
                {
                    throw new ArgumentException("要给 " + SourceArgument + " 和 " + NameArgument);
                }

                TryGetArgument(CamerasArgument, out string cameras);
                Import(source, name, cameras);
                Debug.Log("SPLAT_IMPORT_DONE");
                exitCode = 0;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                EditorApplication.Exit(exitCode);
            }
        }

        /// <summary>
        /// 复制并导入；cameras 可以为空。已有同名的会被覆盖并重新导入
        /// 导入选项：Spark 压缩、COLMAP 的坐标约定、不剪高斯
        /// </summary>
        public static GsplatAsset Import(string sourcePly, string name, string sourceCameras)
        {
            if (!NamePattern.IsMatch(name))
            {
                throw new ArgumentException("名字要用帕斯卡命名（大写字母开头，只有字母和数字）：" + name);
            }

            if (!File.Exists(sourcePly))
            {
                throw new FileNotFoundException("找不到场景文件", sourcePly);
            }

            string plyPath = PlyPath(name);
            Directory.CreateDirectory(FullPath(FolderPath(name)));
            File.Copy(sourcePly, FullPath(plyPath), true);
            if (!string.IsNullOrEmpty(sourceCameras))
            {
                File.Copy(sourceCameras, FullPath(CamerasPath(name)), true);
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            GsplatImporter importer = AssetImporter.GetAtPath(plyPath) as GsplatImporter;
            if (importer == null)
            {
                throw new InvalidOperationException(plyPath + " 没有由 3DGS 插件的导入器导入；插件没装好？");
            }

            importer.Compression = CompressionMode.Spark;
            importer.SourceCoordinates = TrainingCoordinates;
            importer.OpacityPruneThreshold = 0f;

            // 直接改字段不会把导入器标成已修改，SaveAndReimport 就不写 .meta、按旧设置导入
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();

            GsplatImporter saved = AssetImporter.GetAtPath(plyPath) as GsplatImporter;
            if (saved == null || saved.SourceCoordinates != TrainingCoordinates || saved.Compression != CompressionMode.Spark)
            {
                throw new InvalidOperationException(plyPath + " 的导入选项没有存进 .meta");
            }

            GsplatAsset asset = AssetDatabase.LoadAssetAtPath<GsplatAsset>(plyPath);
            if (asset == null || asset.SplatCount == 0)
            {
                throw new InvalidOperationException(plyPath + " 导入后没有高斯");
            }

            Debug.Log("[SplatImport] " + name + ": " + asset.SplatCount + " splats, SH bands " + asset.SHBands);
            return asset;
        }

        public static string FolderPath(string name)
        {
            return SplatRoot + "/" + name;
        }

        public static string PlyPath(string name)
        {
            return FolderPath(name) + "/" + name + ".ply";
        }

        public static string CamerasPath(string name)
        {
            return FolderPath(name) + "/" + CamerasFileName;
        }

        /// <summary>
        /// 工程里的资产路径换成磁盘上的完整路径
        /// </summary>
        public static string FullPath(string assetPath)
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath));
        }

        static bool TryGetArgument(string name, out string value)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (int i = 0; i < arguments.Length - 1; i++)
            {
                if (arguments[i] == name)
                {
                    value = arguments[i + 1];
                    return true;
                }
            }

            value = null;
            return false;
        }
    }
}
