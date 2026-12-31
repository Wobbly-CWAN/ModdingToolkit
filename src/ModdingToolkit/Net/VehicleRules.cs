// Who gets a seat in ModVehicles.MovePlayers. No Unity or game types: the offline tests compile this file.
using System;

namespace ModdingToolkit
{
    internal static class VehicleRules
    {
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
