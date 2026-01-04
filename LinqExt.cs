using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace RoboCopyBackup;

public static class LinqExt
{
    public static IEnumerable<TResult> LeftOuterJoin<TLeft, TRight, TKey, TResult>( this IEnumerable<TLeft> left, IEnumerable<TRight> right, Func<TLeft, TKey> leftKey, Func<TRight, TKey> rightKey,
        Func<TLeft, TRight?, TResult> result )
    {
        return left.GroupJoin( right, leftKey, rightKey, ( l, r ) => new { l, r } )
                .SelectMany(
                    o => o.r.DefaultIfEmpty( ),
                    ( l, r ) => new { lft = l.l, rght = r } )
                .Select( o => result.Invoke( o.lft, o.rght ) );
    }

    public static string CalculateMD5( string filePath )
    {
        using ( var md5 = MD5.Create( ) )
        {
            using ( var stream = File.OpenRead( filePath ) )
            {
                var hash = md5.ComputeHash( stream );
                return BitConverter.ToString( hash ).Replace( "-", "" ).ToLower( );
            }
        }
    }
}
