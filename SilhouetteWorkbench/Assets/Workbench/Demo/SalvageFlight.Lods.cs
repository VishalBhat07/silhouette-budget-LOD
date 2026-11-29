using System.Collections.Generic;
using UnityEngine;

namespace Workbench.Demo
{
    public sealed partial class SalvageFlight
    {
        public WorkbenchController FlightLods { get; private set; }

        readonly List<PartLods> flightParts = new();
        Transform stationGrapple;
        Transform stationHardware;

        void BuildFlightLods()
        {
            var assets = Resources.Load<FlightLodAssets>("FlightLodAssets");
            var root = Shuttle.Root;
            foreach (var side in new[] { -1, 1 })
            {
                string name = side < 0 ? "port" : "starboard";
                float z = side < 0 ? -1.6f : -1.3f;
                Place("turbine_cage", $"shuttle-{name}-engine", root, steel,
                    new Vector3(side * 1.95f, -.08f, z - .97f), Quaternion.identity, .43f);
                var fin = Shuttle.Fins[side < 0 ? 0 : 2];
                for (int i = 0; i < fin.childCount; i++)
                {
                    var detail = fin.GetChild(i);
                    if (detail.name == "Radiator slat") detail.GetComponent<Renderer>().enabled = false;
                }
                Place("heat_exchanger", $"shuttle-{name}-fin", fin, pale,
                    new Vector3(side * .62f, .12f, -.03f), Quaternion.Euler(0, 90, 0), .82f);
                Place("docking_clamp", $"shuttle-{name}-gear", Shuttle.Gear[side < 0 ? 1 : 2], steel,
                    new Vector3(0, -.48f, -.22f), Quaternion.Euler(180, 0, 0), .27f);
                Place("heat_exchanger", $"aperture-{name}-coolant", aperture, steel,
                    new Vector3(side * 8.2f, -4.1f, -.6f), Quaternion.identity, 1.6f);
                Place("turbine_cage", $"aperture-{name}-coupling", aperture, pale,
                    new Vector3(side * 8.8f, 2.7f, -.8f), Quaternion.Euler(0, 24 * side, 0), 1.3f);
            }
            Place("service_grille", "shuttle-cabin-grille", Shuttle.CockpitEye.parent, steel,
                new Vector3(0, .064f, 2.59f), Quaternion.Euler(85, 0, 0), .25f);
            Place("dish_antenna", "relay-dish-array", relayDish, steel,
                new Vector3(0, 0, 0), Quaternion.Euler(-90, 0, 0), 1.6f);
            Place("docking_clamp", "relay-grapple-jaws", stationGrapple, steel,
                new Vector3(-9.65f, 3.1f, 5.45f), Quaternion.Euler(0, -35, 0), .95f);
            Place("turbine_cage", "relay-power-coupling", stationHardware, pale,
                new Vector3(18.5f, 4.55f, 254.2f), Quaternion.Euler(0, 90, 0), 1.55f);
            Place("heat_exchanger", "relay-pad-coolant", stationHardware, steel,
                new Vector3(17.0f, 3.55f, 251.9f), Quaternion.Euler(0, -29, 0), 1.55f);
            Place("radiator", "relay-heat-rejection", stationHardware, steel,
                new Vector3(20.3f, 3.45f, 260.1f), Quaternion.Euler(0, 20, 0), 1.1f);

            var controller = new GameObject("Flight triangle budget");
            controller.SetActive(false);
            controller.transform.SetParent(world, false);
            FlightLods = controller.AddComponent<WorkbenchController>();
            FlightLods.Configure(ChaseCamera, flightParts.ToArray(), 64000);
            controller.SetActive(true);

            void Place(string family, string id, Transform parent, Material material,
                Vector3 position, Quaternion rotation, float scale)
            {
                flightParts.Add(assets.Place(family, id, parent, material, position, rotation, scale));
            }
        }
    }
}
