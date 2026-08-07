/**
 * ModelGlbConverter.cs
 *
 * Convierte modelos FBX del proyecto a glTF-Binary (.glb), un archivo de salida por cada FBX.
 *
 * Main responsibilities:
 * - Exportar la carpeta Resources/Models completa a .glb con una sola accion.
 * - Exportar solo los FBX seleccionados en el Project window.
 * - Dejar los .glb listos para subirlos a Supabase, que es el unico formato que la app puede
 *   cargar en runtime (Unity no tiene importador de FBX en runtime).
 *
 * Related elements:
 * - MicroverseApp.TryLoadGltfWithInstalledImporter
 * - com.unity.cloud.gltfast
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GLTFast.Export;
using UnityEditor;
using UnityEngine;

// Los MenuItem estan pensados para `static void`, pero la API de exportacion es asincrona.
// ReSharper disable Unity.IncorrectMethodSignature

namespace Microverse.EditorTools
{
    internal static class ModelGlbConverter
    {
        private const string ResourcesModelsFolder = "Assets/Microverse/Resources/Models";

        // Los .glb se escriben FUERA de Resources: dos assets con el mismo nombre base dentro de
        // Resources harian ambiguo a Resources.Load. Esta carpeta es la fuente para subir a Supabase.
        private const string OutputFolder = "Assets/Microverse/Models/Glb";

        [MenuItem("Microverse/Models/Convert Resources FBX to GLB", false, 40)]
        private static async Task ConvertResourcesFolderMenu()
        {
            List<string> paths = FbxPathsUnder(ResourcesModelsFolder);
            if (paths.Count == 0)
            {
                EditorUtility.DisplayDialog(
                    "Microverse",
                    "No se encontraron archivos .fbx en " + ResourcesModelsFolder + ".",
                    "OK");
                return;
            }

            await ConvertAll(paths);
        }

        [MenuItem("Microverse/Models/Convert Selected FBX to GLB", true)]
        private static bool ConvertSelectionMenuValidate()
        {
            return SelectedFbxPaths().Count > 0;
        }

        [MenuItem("Microverse/Models/Convert Selected FBX to GLB", false, 41)]
        private static async Task ConvertSelectionMenu()
        {
            await ConvertAll(SelectedFbxPaths());
        }

        private static async Task ConvertAll(List<string> assetPaths)
        {
            int converted = 0;
            List<string> failed = new List<string>();
            Directory.CreateDirectory(OutputFolder);

            try
            {
                for (int i = 0; i < assetPaths.Count; i++)
                {
                    string assetPath = assetPaths[i];
                    EditorUtility.DisplayProgressBar(
                        "Microverse - FBX a GLB",
                        Path.GetFileName(assetPath),
                        assetPaths.Count == 0 ? 1f : (float)i / assetPaths.Count);

                    bool ok = await ConvertSingle(assetPath);
                    if (ok)
                    {
                        converted++;
                    }
                    else
                    {
                        failed.Add(assetPath);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.Refresh();
            }

            string summary = converted + " de " + assetPaths.Count + " modelos exportados a .glb en " + OutputFolder + ".";
            if (failed.Count > 0)
            {
                summary += "\n\nFallaron:\n- " + string.Join("\n- ", failed);
            }

            Debug.Log("[Microverse] " + summary);
            EditorUtility.DisplayDialog("Microverse", summary, "OK");
        }

        private static async Task<bool> ConvertSingle(string assetPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                Debug.LogWarning("[Microverse] No se pudo abrir como modelo: " + assetPath);
                return false;
            }

            string modelName = Path.GetFileNameWithoutExtension(assetPath);
            string outputPath = Path.Combine(OutputFolder, modelName + ".glb");

            try
            {
                ExportSettings exportSettings = new ExportSettings
                {
                    Format = GltfFormat.Binary,
                    ImageDestination = ImageDestination.MainBuffer,
                    FileConflictResolution = FileConflictResolution.Overwrite
                };

                // El root de un asset de modelo nunca esta "activo en jerarquia" porque no vive en
                // una escena, asi que hay que desactivar este filtro o no se exporta nada.
                GameObjectExportSettings objectSettings = new GameObjectExportSettings
                {
                    OnlyActiveInHierarchy = false
                };

                GameObjectExport export = new GameObjectExport(exportSettings, objectSettings);
                export.AddScene(new[] { prefab }, modelName);
                return await export.SaveToFileAndDispose(outputPath);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return false;
            }
        }

        private static List<string> SelectedFbxPaths()
        {
            List<string> paths = new List<string>();
            UnityEngine.Object[] selection = Selection.GetFiltered<UnityEngine.Object>(SelectionMode.Assets);

            for (int i = 0; i < selection.Length; i++)
            {
                string path = AssetDatabase.GetAssetPath(selection[i]);
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                if (AssetDatabase.IsValidFolder(path))
                {
                    AddRange(paths, FbxPathsUnder(path));
                }
                else if (IsFbx(path) && !paths.Contains(path))
                {
                    paths.Add(path);
                }
            }

            return paths;
        }

        private static List<string> FbxPathsUnder(string folder)
        {
            List<string> paths = new List<string>();
            if (!AssetDatabase.IsValidFolder(folder))
            {
                return paths;
            }

            string[] guids = AssetDatabase.FindAssets("t:Model", new[] { folder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (IsFbx(path) && !paths.Contains(path))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(StringComparer.Ordinal);
            return paths;
        }

        private static void AddRange(List<string> target, List<string> source)
        {
            for (int i = 0; i < source.Count; i++)
            {
                if (!target.Contains(source[i]))
                {
                    target.Add(source[i]);
                }
            }
        }

        private static bool IsFbx(string path)
        {
            return !string.IsNullOrEmpty(path)
                && ".fbx".Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase);
        }
    }
}
