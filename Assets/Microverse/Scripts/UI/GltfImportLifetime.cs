/**
 * GltfImportLifetime.cs
 *
 * Mantiene vivo el GltfImport de glTFast mientras exista el modelo instanciado.
 *
 * Main responsibilities:
 * - Guardar la instancia de GltfImport que creo las mallas del modelo en escena.
 * - Liberarla (Dispose) recien cuando el GameObject del modelo se destruye.
 *
 * Related elements:
 * - MicroverseApp.TryLoadGltfWithInstalledImporter
 * - GLTFast.GltfImport
 *
 * Importante: GltfImport.Dispose() hace Object.Destroy() de TODAS las mallas y materiales que
 * genero. Si se llama apenas termina la carga (como hacia el codigo anterior), el modelo queda
 * instanciado pero sus mallas mueren al final de ese frame y nunca se dibuja nada.
 */
using GLTFast;
using UnityEngine;

namespace Microverse.UI
{
    public class GltfImportLifetime : MonoBehaviour
    {
        private GltfImport import;

        public void Attach(GltfImport value)
        {
            if (import != null && !ReferenceEquals(import, value))
            {
                import.Dispose();
            }

            import = value;
        }

        private void OnDestroy()
        {
            if (import != null)
            {
                import.Dispose();
                import = null;
            }
        }
    }
}
