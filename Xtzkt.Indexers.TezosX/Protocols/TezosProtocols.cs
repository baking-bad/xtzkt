using Xtzkt.Indexers.TezosX.Protocols;
using Xtzkt.Indexers.TezosX.Services;

namespace Xtzkt.Indexers.TezosX
{
    public static class TezosProtocols
    {
        static bool? Fallback = null;

        public static void AddTezosProtocols(this IServiceCollection services)
        {
            services.AddScoped<Proto01Handler>();
            services.AddScoped<Proto02Handler>();
            services.AddScoped<Proto03Handler>();
            services.AddScoped<Proto04Handler>();
            services.AddScoped<Proto05Handler>();
            services.AddScoped<Proto06Handler>();
            services.AddScoped<Proto07Handler>();
            services.AddScoped<Proto08Handler>();
            services.AddScoped<Proto09Handler>();
            services.AddScoped<Proto10Handler>();
            services.AddScoped<Proto11Handler>();
        }

        public static ProtocolHandler GetProtocolHandler(this IServiceProvider services, string? kernel)
        {
            if (GetKernelHandler(services, kernel) is ProtocolHandler handler)
                return handler;

            if (!FallbackToLatestKernel(services))
                throw new NotImplementedException($"Kernel {kernel} is not supported. Set FallbackToLatestKernel=true to index unknown kernels with the latest kernel handler");

            // the handler of the latest kernel; keep in sync with the switch below
            return services.GetRequiredService<Proto11Handler>();
        }

        static ProtocolHandler? GetKernelHandler(IServiceProvider services, string? kernel)
        {
            return kernel switch
            {
                #region etherlink
                // Genesis 0.0
                "0x0021b5a05595104efcbf3d86346ce900040111959087ab4e5a2d222a614dc175ad" => services.GetRequiredService<Proto01Handler>(),
                // Genesis 0.1
                "0x00d84727b4afdae430cb694115a672bebfe6cd8c6ccc358298bd29f496c3626519" => services.GetRequiredService<Proto01Handler>(),
                // Etherlink 1.0
                "0x00e58c94bd5a793b09e8b127a1fcf4958c72ca6f86078a78760b41415fb3a7801d" => services.GetRequiredService<Proto01Handler>(),
                // Etherlink 1.1
                "0x00157c3416b2fcf3b3df1e09a2a5f72e293a9037f9cc94a51a0567393e525ced4b" => services.GetRequiredService<Proto01Handler>(),
                // Bifrost 2.0
                "0x00fda6968ec17ed11dee02dc91d15606e6f02c8d7e00d8baeaee24fc0188898261" => services.GetRequiredService<Proto02Handler>(),
                // Calypso 3.0
                "0x00224058a50dbf4c0b5f6d5e4ee672cd63d0911959b335e587b4112a7eea7b2323" => services.GetRequiredService<Proto03Handler>(),
                // Calypso 3.1
                "0x008ce0e105f0f1446d78430badcc83aa5672c66bf0bc4fb51962cb765c80e8a60e" => services.GetRequiredService<Proto04Handler>(),
                // Dionysus 4.0
                "0x0008105ea6fb0e4331d7bbc93f0e8843ae91eeb235741054cb2b345ac2d19b9ec9" => services.GetRequiredService<Proto05Handler>(),
                // Dionysus 4.1
                "0x0001010d789e7cccc25c785cf73a658574ed0995ef36b8416a46ab0ddc6b058b39" => services.GetRequiredService<Proto05Handler>(),
                // Ebisu 5.0
                "0x00fea18ffecd0563f942b8b4c67911302754d7e505b5b5672ff03cb927b79ba830" => services.GetRequiredService<Proto06Handler>(),
                // Farfadet 6.0
                "0x0079e0f348b608ce486c9e5e1fdf84b650019922bf3383b562522c2c8f60a098da" => services.GetRequiredService<Proto07Handler>(),
                // Farfadet 6.1
                "0x0056aea7f98b2bc4d18edb450b2f098f6e95e5356f30a1fac2b50080f3e482bad1" => services.GetRequiredService<Proto08Handler>(),
                // Farfadet 6.2
                "0x00a932181ea0b3446ec1d509c33680a473f133bd1aa92d144d2011fe9fd1e2787f" => services.GetRequiredService<Proto09Handler>(),
                // Farfadet 6.3
                "0x0005d2c53f57df68b2027ecf592169cf8ce0ee7b3a6ecc215d58e42733c6eed131" => services.GetRequiredService<Proto09Handler>(),
                // Farfadet 6.4
                "0x00625d22abf10a520cae5489b7e19df70219a150d336ee6dc0a8eb4c21eca43c1b" => services.GetRequiredService<Proto09Handler>(),
                // Farfadet 6.5
                "0x007c73209bc68c2e0099e105b92ef4c674387532afbf5d51b7f1043472f9d65e9b" => services.GetRequiredService<Proto09Handler>(),
                // Farfadet 6.6
                "0x0083d8142e9c5f2a35ead6eb31d6344f3803f90eacb03ccfb6c482df353f85908a" => services.GetRequiredService<Proto09Handler>(),
                #endregion

                #region tezos x
                // Ganesha 7.0
                "0x008c903318dfc0016de771f981069498f7774f3c35ffcc3f2dce63f5a3b6d03df6" => services.GetRequiredService<Proto10Handler>(),
                // Ganesha 7.1
                "0x00db5a8b279b9915f7ffef420347b5d9667ac4e73a9c766b7ef71513f748f52c67" => services.GetRequiredService<Proto10Handler>(),
                // Ganesha 7.2
                "0x009e07373751a43acbf0cd747b404f45130e0ad561c4b7da937e02eb812bd0f7e8" => services.GetRequiredService<Proto10Handler>(),
                // Ganesha 7.3
                "0x00e65e70dcbb99681c8a75eb1425b24ae8114a2f79f665ed8ecba905ab5285f595" => services.GetRequiredService<Proto10Handler>(),
                // Horus 8.0
                "0x0098890c787a228c5c170059915e99af5d991e9d37505148f3ddf1e66186ec84eb" => services.GetRequiredService<Proto11Handler>(),
                // Horus 8.1
                "0x00313685b93215b8d7a82d938b5b06a50f2e5d5bcd66f681036a28e81f9946aec0" => services.GetRequiredService<Proto11Handler>(),

                // TODO: remove it after previewnet reset
                "0x00a237d1781d29dbcc7b9621684831f7c553946aca808acaf404d6818dc39b18e3" => services.GetRequiredService<Proto10Handler>(), // v0.1
                "0x007a6ac98660fa68cab09abfb3a59be93ccf4a5d47aeb44a00ffb0a3babdba448a" => services.GetRequiredService<Proto10Handler>(), // v0.7
                "0x007491e390ec047ffa4edb877c25b41cc46d72884aaa8fa367b952f0c57b85140f" => services.GetRequiredService<Proto10Handler>(), // v0.9
                "0x005f5acc7705865ed1e40561a7c5ceba8b59364a3df39b378c8e4d96350b7135ac" => services.GetRequiredService<Proto10Handler>(), // v0.10
                "0x00b14aa3ca1379bcb6b607cb5917572ecda788d63240727c01dec75ffa4bc75c25" => services.GetRequiredService<Proto10Handler>(), // v0.10                
                "0x00caf818b747d3c33410b0fb0fbd12aa3bf66d96dcdcef84f9377e236fe329bb7f" => services.GetRequiredService<Proto11Handler>(), // v8.0-rc
                #endregion

                _ => null
            };
        }

        static bool FallbackToLatestKernel(IServiceProvider services)
        {
            return Fallback ??= services.GetRequiredService<IConfiguration>()
                .GetTezosProtocolsConfig()
                .FallbackToLatestKernel;
        }
    }
}
