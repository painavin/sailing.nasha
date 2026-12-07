/*
 * Module Name
 *
 *      Visibility.cs
 *
 * Abstract
 *
 *      Who may see a piece of content. Checked on the server for every request.
 *
 * Author
 *
 *      Navin Pai
 *
 */
namespace NashaLib.Domain;

// Private is zero so unset or default(Visibility) content is never exposed.
public enum Visibility
{
    Private = 0,
    Crew = 1,
    Public = 2,
}
