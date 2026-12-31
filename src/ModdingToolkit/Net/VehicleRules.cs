// Who gets a seat in ModVehicles.MovePlayers. No Unity or game types: the offline tests compile this file.
using System;

namespace ModdingToolkit
{
    internal static class VehicleRules
    {
        /// <summary>A speed MovePlayers takes: 0 or more, and a number.</summary>
        internal static bool SpeedOk(float speed) => speed >= 0f && !float.IsInfinity(speed);

        /// <summary>The pilot's camera looks the plane's way: at most 15 degrees off, around the circle.</summary>
        internal static bool Looks(float inputYaw, float heading)
        {
            float off = Math.Abs((inputYaw - heading) % 360f);
            return Math.Min(off, 360f - off) <= 15f;
        }

        /// <summary>
        /// Whether a held vehicle may go: a plane once its pilot looks its way, or after a second; anything else at once. A plane
        /// switched on while the camera looks elsewhere turns there.
        /// </summary>
        internal static bool Ready(bool plane, bool looks, float waited) => !plane || looks || waited >= 1f;

        /// <summary>
        /// The owner's choice C (a car of three into a one-seater): true, those without a seat get out and the rest go; false, the
        /// whole move is refused (SeatTaken). Only <see cref="Fit"/> reads it.
        /// </summary>
        private static readonly bool ExtrasGetOut = true;

        /// <summary>
        /// The first <paramref name="going"/> riders, in seat order, go and the others are left out. False: nobody goes, the move is
        /// refused (riders, and no seat for any or, with the other choice, not for all).
        /// </summary>
        internal static bool Fit(int riders, int freeSeats, out int going)
        {
            going = Math.Max(0, Math.Min(riders, freeSeats));
            if (riders <= 0) return true;
            return going > 0 && (ExtrasGetOut || going == riders);
        }
    }
}
