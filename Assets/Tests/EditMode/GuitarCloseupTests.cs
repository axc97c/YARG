using NUnit.Framework;
using UnityEngine;

namespace YARG.Tests.EditMode
{
    public class GuitarCloseupTests
    {
        // The built-in guitars have their neck along Z and face up, converted ones have it along -X and face forwards
        [Test]
        public void CloseupCameraIsAtTheSamePlaceForEveryInstrument()
        {
            var (builtInLook, builtInCamera) = GetTargets(Quaternion.identity);
            var turn = Quaternion.LookRotation(Vector3.right, Vector3.forward);
            var (look, camera) = GetTargets(turn);

            Assert.That(builtInCamera.y, Is.EqualTo(0.5f).Within(0.001f), "In front of the strings");
            Assert.That(Vector3.Distance(look, turn * builtInLook), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(camera, turn * builtInCamera), Is.LessThan(0.001f));
        }

        private static (Vector3 Look, Vector3 Camera) GetTargets(Quaternion turn)
        {
            var guitar = new GameObject("Guitar");
            try
            {
                var anchors = guitar.AddComponent(ProductionObjects.Find("YARG.Venue.Instruments.GuitarInstrumentAnchors"));
                Transform Mark(string name, Vector3 place)
                {
                    var mark = new GameObject(name).transform;
                    mark.SetParent(guitar.transform, false);
                    mark.SetLocalPositionAndRotation(turn * place, turn);
                    ProductionObjects.SetMember(anchors, name, mark);
                    return mark;
                }

                Mark("Fret1", new Vector3(0f, 0f, -0.6f));
                Mark("Fret20", new Vector3(0f, 0f, -0.2f));
                Mark("StrumTarget", Vector3.zero);
                var targets = ProductionObjects.Call(anchors, "GetCloseupCamTargets");
                return (((Transform) ProductionObjects.GetMember(targets, "Item1")).position,
                    ((Transform) ProductionObjects.GetMember(targets, "Item2")).position);
            }
            finally
            {
                Object.DestroyImmediate(guitar);
            }
        }
    }
}
