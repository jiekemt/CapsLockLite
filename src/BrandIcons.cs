using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal enum BrandMark
    {
        GitHub,
        Gitee,
        Bilibili
    }

    /// <summary>
    /// Official brand marks (GitHub Octocat, Gitee circle-G and Bilibili TV) drawn
    /// as white-on-transparent bitmaps over brand-coloured rounded tiles. The
    /// bitmaps are high-resolution rasters of the official Simple Icons SVG paths
    /// embedded below, so they never depend on files shipped beside the exe or on
    /// a network request at paint time.
    /// </summary>
    internal static class BrandIcons
    {
        private static readonly object Sync = new object();
        private static Bitmap _github;
        private static Bitmap _gitee;
        private static Bitmap _bilibili;

        private const string GitHubPng =
            "iVBORw0KGgoAAAANSUhEUgAAAMAAAADACAYAAABS3GwHAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMA" +
            "AA7DAcdvqGQAABfBSURBVHhe7Z19yF3VlYfNJX/kD6ERLDhMSpUqjUwCkSq1EGlCIySMwyiNNNKEKrVMREMTaqlFpRUVFWdIBi1x" +
            "iEMsSVGIgwEtTWmGpGhJSi0RkpJIBSMGDJhiYAINNNzM87t33bf3/bjv/drnnLXPXQ/s7LNP7nvO3nuttb/O/rgiCIIgmFAWmB8k" +
            "5vLly9fgLTKna91bsmDBgoX4V+JfrXsduHeee+cteFr/cO8c9y7gX2o0Gmda/xMkJQxgDKTIuKVcXo+iLuX6y7rGLSV8pX6TCp59" +
            "Ee8U7gPz35fPez7oMpxgSMIABgQFXIy3Cv/r+CtwUvJWyV41xOksngzjPdzviNdhnO4FfQgD6AFKpdJ9JZdS+LUolJQ+G4i7jEGG" +
            "8Fvzo5aYgzCALkzh1+B/A/9WlGZh6z9qAGk6iidD+F/zL7X+Y8KZeANoNptqs38HtxGluLZ1s+ZgDGoevUZ6f45TTTGxTKQBoACL" +
            "cRu4/DYKoFJ/YiEfZAC/IB/24iau3zAxBoCgNfy4lkuV9ncgbA1PBgZ5oybRQZxqhf04jTrVntobAIJdhNvM5Y8QqotRG++QX/om" +
            "8Z9c7sCvdee5tgaAENXMeYjLB0PxR0OGgPcy+fcfuFo2j2pnAAjtGtyDXD6E0DR2H4wJ+anm0Eu4nzUaDX1vqA21MQBT/B9xuRnF" +
            "j/Z9AZC/6ifsxT1dF0PI3gAQitr4j3L5cCh+OZghqGn0Y1zWfYSsDaDZbGpUZydCmIjxe29gCOfwtlEbqFbIkiwNgIy/Frcdxb/T" +
            "bgUVgizewXsAQzjRvpMPDfOzgIxeSKn/GP7JUH4/IAt9TDyGbLYjm6SzYIsmmxqAjNVMTDV3NP04cAoy0roFNYteb9/xjfsagAxV" +
            "qf8Ml4dC+f2DjLToZx8y251DbeC6BiATl+C9alVskBkYgPoE93juG7itAci8NXjHQvnzBdktwztCQbaxfccf7gxATR7cT3G/IgOn" +
            "rZsN8gMZav3zHoxgJzJ1953GVROIDNLX3D1kmEr/oGYgW029vtvTV2Q3NQCZsxKnJk8of01BtlpWegw5uxnCdmEAVI9ryRQ1eWLW" +
            "Zs1BxlprvQ93r92qlMoNAOXXyqw3lTHtO0HdQdZaa70b2T/cvlMdlRoAGbCVzNAwZ20WnweDg9yfRwe2W7ASKusEk/DnyYDKS4Cg" +
            "emgOaYH+JlzpO1WUbgAkVsOcu0isizZg4AN04gA6cTfugt0qhVINwJR/H4mMiWzBLNCNd9CNdWUaQakGQLNHyr/egkEwCzOC23Gl" +
            "7EpRWidYnZ1Q/qAf6Ii+B+1Ra8FuFUopBkBiHiFhWy0YBPOighKdecGChVK4AVDy34+n6cxBMDAYwWZ050kLFkahfQASoCZPjPMH" +
            "I0NNoMU1OyyYnMIMgIirLafpDfGFNxgZdEjfBrSmoJAVZoUYACW/dlzWxLZQ/mBsZATo0mqcFt8nJbkBEFnt03OEyGZ1oETgG3Tq" +
            "DDp1E05bsSQjeSeYiGq4M5Q/SAo6tQTd2mPBZCQ1AJo+G4iodmIOguSgW5o2/4gFk5CsCYTyt9Z/Eslo9weFgQGoP6DpEjrLYGyS" +
            "GACR0iIHKb+MoHB4l/at1/71HbQLtHaLU+f7qzgdaheGmBDyVtujH8D9EaejWXWWcWe6gvp9muBYygYGigvvUn9g7C3bkxgApf9u" +
            "IlPa7E4y4Ib51pXy/1p8rWHYf8bX2V+xuH4EyD+dR/wL3AHy+93WzR6gA/eTz7ssWDjE7SDvU00w1hTqsQ2AhEvBkndOekHCTyCM" +
            "5Rbsi4wBdweX38WtIa7xUW4eyCuV6p0D9A637/aHv1Mh82k7VA6883F04SkLjsRYBqBE4/5MRpV2EAXve4pEP27BocBYtdHWD3Bx" +
            "hsAMyFc1J54jX17BjbTlOfn7Nn9b2j5OxFn9geU41VQjMdYoEBHQqq5ST2Hhff9jl0OD4ZzBbeMZ1xH3HbiJOAhuPsgDKfsTyhPy" +
            "ZtwzwUaWzSgQV60v2WnBkRi5BuDFsvS326Fy4J3nENLnLTg2PE8d559wqWbcRDWNSHfyg/CoAZbxrOMWLA3Ssgm9GOmMgpEMgBfK" +
            "8jTVoZRRnw68cz8JvcuCyeC5S3HaeXqV3SoU3qWOm3ZRnoJ3l3bIB+/XmcCqCZN+VRUYwWc8t9RWAenRqNCNuKENeSQDIJHazaH0" +
            "1fwkdOxOz3yQLu1hqS/ZQ48aSQh42vlMwviIsBRc9xTWZ/yhhuz4e9VO1/B32i1P+yX9I059GBmKStpR4qjhywdwScbQ54I8/A3P" +
            "L31zM9K2A93YZsGBGdoASKCEcJxEln4CI4lcRyI1Fl0YvEPHq6pvo3UMs+D/1G84ipOyvy+f357CJWlGDArxkAEsw1ct/GXczXLE" +
            "Y1ZTjt+oxnmW/3saV2i/B/14hnck/Vo7CEoj770FJ7kUBwl8lZdVRZmjTStJ60ncX3GHCGvDXh3S4Xb0iLhdSVzX4p7BaVfmv+He" +
            "5n5p5yrwrjtxlaA0WzSKgXdIASrDolEavFJ9nWyHS4l76V/DeWelOgJDfZAdahiUh2vEpBJ497ROYxlQnapazXaolLiXuseOqEJO" +
            "3fD+R3EDj+gNbAA8dBUZWsooSQ9KF2YwPFUYXTe8X/PBBj6QYxgD0CnsVTL2xKegeFDAyuU0jK4OZAA8cAUJ06HUQeAedFXfdQba" +
            "fXBQA6is7R8EozCozvY1gGazeT0WFXt5BlmBzq7ACPp+kBukBnjU/KopbapAMDooXekfSHtBXPrq7rwGoNIfz8sRl3F8Uh64Kaio" +
            "BfRNYt6Ry341wHd5iItZksRDC1vclC5BT1zV1OjMv9nlnPQ0AP5Qiu/qgGPipBopcIxDGWlqRs+Cc74aQB++NPHNE7eaH/jln8x3" +
            "gbUcem7LP18N8B279MRXzA/84nFTtJ66POd0aJRf25x8KuuxWy4gTlrS+AULBs5oNptL0JmPLegKdGfOnUR61QDrvSm/UJOMTI5m" +
            "kF/czhZAd+bsz85pAE6bPx2+aX7gj3813x29dHpWE8h5NaaF3NoRTLuSBc5Ad7QqTTsEet1g4DbiNm2L9blqAM/n9+ow5VB+p9DG" +
            "1u5xQ6/LLYu5aoG5DEDbCbqDyD9LBr9lwcApyOhFZPWaBb2hHQKnMa0JRMQ1+qNtLVxVYcQpyT6QQTmYHpW2WfKQaPuUqZ3kptUA" +
            "RFofv7wpv7YVUdMnlD8TkJVWhd2D7Nyt4iNO02aIzmwCfcN8N5CZ2scmVoNlBk2hE3hPtEOumKbj05pA9OK125ubL3lY63tk5E0W" +
            "DDID+WkawofolJuZvMTnPDp1lQX/XgPwH4s9Kb8gPh5LkGBAkJ921HiuHfIBcdLGZ1N63m0ApW9nNx/ERzuu7bdgkCnI8CVk6aoJ" +
            "263r3X0AV+1/Ms7teHIwOB5rAZjS9ak+AO3/k0S2tC305gMLPUw7bbUFg8xBnq76AsTlAnG5CnepVQNwQ+1/F8pv/Jf5QQ1At1QL" +
            "vNwOVQ/x0ZaRrW8UHQNws4qHuGg7wkJ3gA7KB5n+2i5d0NH5Th/A0zK2o2RWqVuNB6VwFKVzI1d0bJoBeFrG5qqkCNKAwulLvpua" +
            "HWNs6XzHADy1/6P5U1OcNYNaOu+qCYRVnm30OZA5yBpPhZvLPkCU/jWGGuAshVyxRxgNCHHRF+GrG7YCrPSTRHrwJ/OD+uLCAIyl" +
            "qgHczNnGEJMf2xm4w820CGqAZTIAT0Ogsdyx/vzFfA98qUGpO/R5s0WBRUYNUHOc1fJXdzrBLogm0ETgqpZvUOrqBHIXYACx8qvm" +
            "OKvll6gGcLEGmIyp9HjNoByc1fILZQBe9tzP9jzeYHCc1fKLPRmA193EgvrSMoAgKA19eLVLF8gAvBxp42436iA9NIHc1PTE5Vo3" +
            "NQCRiUPwgtKRAUTbOyiNy5cvu/nwKmQAseVgUBrU9F4mXrZw1QmmdIjDsOuPq6NuZQCeNjANA6g5ngo54nJBBuDpy1wYQP35ovke" +
            "OOeqCQRhAPXHlYxlAG6mIFAleSodgmLwZAAXZQCe5mZEDVB/PMn4rAzA0zCox1PGg0SoA7xgwQJPo0CtvUE/al9XjzKn2Wx6PFcq" +
            "SAAG4O2Q89MyAG/rcOMk+PryVfO98JHWBHszAG+ZFKRjpfleOK0lkVEDBIWDnmm2r7cjuE43wNVSRCK1zNuc8SAJK5Gtt4mXZ9QH" +
            "kHV6qwXWmx/UBHTsW3bphlYNYNfeDOCb5gc1AOVXyX9nO+SDTqHfMQAdauwGLHNlNINqxSpk6modALR0vmUARO6P8p0RzaCa4LT5" +
            "09L5Th/A4578D1rVGWQMMtSX3w3tkB86Ot8ygEajcYIbntYFyEK1ae/GdijImK3I0tUqMEGcjsrv9AGEu1oAo/y+XQYZotLfowyJ" +
            "02kMoLUOxrUBEMkVRNbV6EEwFCr9XS2BNKZ0vdsAfm++KzCAJ3HRF8gMZHY1zmsNPqXrUwaApXrsCCtemh36WDsU5ALKv91p6T9N" +
            "1xeY36LZbJ7kPz0dmdqCzLxIvG7CnbJbgWPQozuQ1ZsWdAW6dIG4XYVrrYPpbgIJl6c0EtlFRHy3BQPHICeN+LzQDrnkQEf5xUwD" +
            "cHtKO5G+lZLlSQsGTsEAdiErz0tbp+n4tCYQkVdJ+5lKXLvlDuK3qdFo7LVg4Ahk81O8n7RDPiGOX+ieAT2tBkDxtUPE4XbILbuo" +
            "CWLNgDNQLA1Xe1f+EzOn/89sAolfmu8Sq53eIDHuOuuTCrJYidtjQc+8Zf4UswwABTtol24hjteQ4YeoCW62W0FFIIO1yOJXyMTd" +
            "dIeZEMdZfdy5DOAUCXL5TaAbGQHeIZU+7TtB2aD8mrH7Zg7Kj56o6fNOO/R35moCiZ+b7xplvEof3L12KygB8nsh7hEuX0UGuXyl" +
            "f4W4ztoDa9ooUAcSp0lMn/AH2RxbRHyVwC04V7Na6walvhYq7Saf17TvZMN1xHnWysc5awB+eB5vfzuUB8T5XozgSIwQFQd5q3n9" +
            "x3JTfvTi8FzKL3o1gaRQ/22X2UCcl+FkBLtItLcleNlCXi4lT39D3qrJk2O+9tTlOZtAHUj0hyQ4yw1rEZpqsaeJ/8s4XQdDgvzV" +
            "3PkB7iHyMMsZudID4v4PuDl3Qe9ZAwj+KHlnmAidwWkFWqFKSdwX457nPZ8gyJ242HN0QMizNeTXPi5VAGpOf87T0V8j/j2PAJi3" +
            "BiAjNN6uTBirM8wz1DHdxnP2dkeG+6pdtOjl6/gb+b9Cq1feo6/cP+M9+3FxOGAX5I1G1LQE9UHypjaFBWm6odFofGDB4VHpyUPG" +
            "gmf0ncTGzxbxuw244+2/Kg7e8THuMS4nejt20r+QfNAkw+24z1qZUyNI0xuW1J7MWwMIHqLF6VonMHI1SFzUC799kFKX33bGmB/l" +
            "94UPw/IuNcU0Dfy3vE/xrO2aA8vbm0njKnzVutqu0P1HrDHQGpL37HpO+hqAkCXxoLHW5pLhO6iKtlmwL7xT1bDeKwMsDeKpE3PU" +
            "VPod7l3efwqXZSeatFyLW0r8O83Muiv8FKT3IPp2uwV7MpAB8DA1FY61Q6PDc15EAOoLDNT+5vdaVyojqHS6A3HQDgKqGbSb2Pu4" +
            "D4jTUZyLEzYpLDQnSjL6Ek6TBFVoXE/8svmQWQCrSX/fmc0DGYAgkw/xwFUWHBmUSfMx7hu0Y8LvW9MdeLebOT/ER7WCMtjF+WrE" +
            "R7MxNU4/yQo/BXnxLvp1iwXnZd5h0G7I3CfscixMkY9jUA+378wPv9caznVKlN2qFOJxlvjchXNzuCBxUaGyibjFyBaQH0/bZVpQ" +
            "Wk08SwbP24c3UOea3y7BfdL+y0pxOw2AuD3SjuLkgo4csuwYiIGbQILnL8Udx8KSfRjhea/zvHtwfUsvElfpbgPEdS9V6yYLuoP4" +
            "aZRHI3alDhw4o+/ITzcDN4EED1ZH8KV2KA08cz1Ce1XCs1s9Qfne4nevWLBUeK8+qf/Qgi4hfipEftwOTR7SjWGUXwxVAwheoqnS" +
            "+jqcdNMjnvkSCv6ABXti71ctVOr5Abzz34mfawPoQE15hPyZqFmxyEd7R2nK81B9s6FqAMELNCb+eDuUDp67GcH13Ubb3t/XUFLD" +
            "e3OaHZtkwCInkM9zuKEHJoauAQTWpramSuGkC9N5pkZ8luP6HtmEsezkd5stWCjE6zCl/2oLuof4anubT8mfSfnodYa03oDrOemt" +
            "F0PXAIIXqa15Hy9OOuwmgfHMnRacF367hd/OWuNZBLwriyWiHUwRvG9vk5IHLM1DM5IBCEpEHTCwox1KBwlZS+m+1oI94XeXcHdj" +
            "BIXP3SnL0BLjenubVCCbVzQ4YsGhGakJ1IGXq6rVErnUTSFNNbhRSm63esJvC50uwbPPkcGft2A2EG9NNf+wHaonpFEHXWjYc+S5" +
            "WiPXAIIXq9opoik08PFI/PYcTl+KixoezbH0V76cJk9cHYKeGtJ4H26siYpjGYAoqimE8AY+XIFMuEA8ZIj34EZf/DADniXDzrkp" +
            "4e3852QgG02s9NHPITJazHISPymD9AVmwp9phOpO/vZI6yEjYGnRtAJtvpUtpENbSNYOk0+SiX9j9QG6IVKav68PMMmG3kjkAUr2" +
            "dRYcGv5esyQ1g/UrOC0EmfXxjP/Xck11pFVzaFGM9o+vRcmJTLRV+f0WrAXISx+8voYb6otvL5IZgCDD1xMxLaZOBgkeb01nFzxL" +
            "a46nDJTwJZ5d23Yy6XO/XfkIqN1fyXSYgcAIdKhdMnhenAwzIuTdZsvGWkB6BvpGNAxjd4JngnU+QVxTHrW0kefFVugjgCxG+jjk" +
            "EXRAK/C2WDAZRRiAPlAlG43hWerU7sblvDdNMAbIXnN87pZute+kI7kBCCKqsdm7iHiSjWp53q08a6sFgwkCubcK1KL6aoUYgCDC" +
            "J4j4vygBdmtc1LeIswAmCNMdLZYqbLy/MAMQFnE1h8Y2Ap6laRdakhlGMDn8kIL0dbsuhEINQFgCknReMILOgRhhBDUHGW9Dd5LP" +
            "MJhJ4QYgSIiWUSZZqmdG8Ka+OditoGYgX62+K1z5RSkGIFDcZ0lYkkTxLO38vA8j0K4SWU9XCKYjHUH5S1t6WpoBCBK2jQS+aMGx" +
            "wQi0oF7zQuKMsBpgyj/w9pkpKNUABAnUSq5k1ZtqA7zd1AZ/sC+fE7EMsG4gNzV7SlX+SkFZt5Lo5PDc/7Omkc4MG6l5xN9p2/Bl" +
            "ONUw2RqU5YF7pAsW5dJJOhluWEi4FrW/QCle2Fde8ldfETVzUDM+3+dd06YH8P+LuKeDQD5HUAajaRfaUbkz3XbO0wVzgDSpaeh2" +
            "LhXx0/D4Fkr+pHtNDUOlBiBUyuJ5Pm82DKAATPn1hbfQcf5+lN4HmIllgL4Yu9hqPCgeyZpCZV3Vyi8qNwBBRmgRyi1kjIsdoIPi" +
            "MBlrIfvB9p1qcWEAQs0M3G1kkN/FDsFYIFsdWXsbBZ6bRUhuDECQORfJHC1u/x4u1SS6oGKQ5UXJFNl+TzK22y5wZQAdyKiX8b5G" +
            "ptV6W49JABlqAEGlvmTqDpcGIMgwHVC3nAyMJlGmIDttXbJcsrRb7nBrAILMO0/mqUmkUSI3RxIF82Ol/mpktwUZJlkUVRSuDaAD" +
            "GfmW1QalD5vxzliKOQTkV6vUx2WxOW8WBiDIUO3Rqc1w5Ur7ZsB7Sz2II1eQSTalfjfZGEAHMlhnit2gkgYXI0UVgww0wvMUMsmm" +
            "1O8mOwMQZLT6Bipp1CxKuQVLrSBvCq29eP5ryOBGZPE4fjalfjdZGkAHMv0Uma+doeUKPycgN8ifQvov5LVGdTS0qQXrWc6T6pC1" +
            "AXRAEJpKodpAC25itKggyFvt9aRT/m8hv7PcNn4mtTAAgUC0z+cO/OvMELIumVJAHiTpI/Gc93Aq7XVoSXyXyQEEph3l7m2OuW07" +
            "f5/todOaam7JGAn+XjtwaHftIGcQos4L+ENLqkPA33xqj8gSkqCT/YeCNP8Vp60oV9hjgrogoSLc7VLslrT7wO8esj/NFlPmvvC7" +
            "t3FaU530APTAIQi5c4rMG7i/SQG60T1c8q24q4DkLFY62ymbDvc/xj2Jy7aZNy6VL4msGvRAp0xuoHOnwzM67Cec5AQSL5BGNWm6" +
            "mzU6XNrFopQgCIIgKJsrrvh/agF4ScovGO0AAAAASUVORK5CYII=";
        private const string GiteePng =
            "iVBORw0KGgoAAAANSUhEUgAAAMAAAADACAYAAABS3GwHAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMA" +
            "AA7DAcdvqGQAABOtSURBVHhe7Z1dqFVlGsc7G2EOjBdeGHjhhVCRMQ4YGKOgpOSgQoGBkpJiMQYGiUaJhSMUjTRRUFKQMQMpGRo6" +
            "VCSkJGQg5JCQkJCBgTBdzIUXXhjjhWzn99/7Wad9ztlnf6619vuu9/nB47vepe71fjzP+/0xdpeTG3fu3BnHWYh7r9yxsbFZPP+e" +
            "57n6e1hg7hyTWchtvYAbJuKaudf5jV/5Df2bqzxfMfdm42+doXEDGAAUcq4p+WLkHmShBMXUu8Lh27/gyBgkP5t7tVarXcV1+sAN" +
            "oAdQOJXqK3l8GFmJos9r/EVgEEbVDOcJ3ze4p3EvNf7CmRE3gDbEovDdIA5qUp1DviEOMgjVFE4LbgCAoqitvprHJ5HVsSp8N4jj" +
            "f3HOIp+YQWT9j2RJ2gDq9foinG3IJpRhfuNlImAM13GOEu8jSLJNpeQMgIxXB3YLj9vIeHVik4f0uIxzBDlOR1od7GRIxgDI5PXI" +
            "X3hci+Jr+NGZAumjJpGaSKoVTiKVbyJV2gDIUCn6FtxdXtr3B2mm+YYDPKqZVFlDqKQBtCj+PjKvlLH5qkIaquP8Bul4CLnVfFsd" +
            "KmUAZNY4soPHvWRWJUdyRoUMgTT9gMd3cLMZ6+iphAGY4j/H4wuu+MVCOt8gjQ/yWAlDiN4A6vX6Wpx3yQxv6pSIagScPbVa7Wjz" +
            "TZxEawAovsbt30bxNzTfOKMAQzhLHuxEopxlrpkbDST4LJT/RR5/dOUfPeTBavLkB/LkddzZ9joaoqoBSODlyPskumZwncAgb36x" +
            "2uAzexU8URiAShZEzZ3t9soJGPLqFHn1DKJ+QtAEbwAk5mLkBInpndyIIM80bLoV0cxysATdB6BduYOE/NaVPz7Is3nk3ZfIK0iw" +
            "S0+CrAFIMDV5/kEibrJXTsSQl1p6rdpAK1CDIjgDILG8yVNByFN1kDcj5+1VEATVBPImT3UhT+eTt18jL9mrIAiiBiBRtCNLs7la" +
            "x+NUHPJaS61VG4x8lenIDYDE0Dqej0gMn9RKCPJcM8iPIyM94mWkBkAiqLP7JYmw3F45CUHeXzAjGNl8wcgMgMhrmOwrIu+zugmD" +
            "DlxBB9Yh2WFgpTISAyDSOnbkCyLtnV1H+qBJs1VI6QvqSh8FqtfrS4jw1678Tga6oNbAd0jpTeFSawCUfymOmj3RrRp0igcDuIlu" +
            "qDlU2lxBaQZA5NTsUcnvO7acGZER4Cyr1Wo6qqVwSjEAIqUqThNc2enIjjMj6IpGhVaUcdhv4X0AIqOhTpX8rvxOT1gr4QsVnM03" +
            "xVGoAZjya5xfx4c7Ts9IZ9AdGUGh/cXCDICAa3nDh0TEJ7mcgUB3NGIoIyhsOXWRBqCti768wRkKdGglunSsKCMoxADq9fpuAu7b" +
            "F51csIL0r01fvuQ+CoSlaj3/dwQ62F1ATnygU7fRKc0R5LrFMlcDIJDq9H5PIH2W18kddEtLJh5Ecls8l2sTiABqG6Mrv1MI6Jbm" +
            "kz5Ccmtd5GYAtPu3E0Dfw+sUCjqmg7heM+/Q5NIEQvm1pFkzvb7GxykFjGBdrVY7bd6BGdoACIja/VJ+X9fvlAY6pxMmHhz2Sqeh" +
            "DYDSX+P9yezltYRXJyy4Iz5GhNrji9AB3XxfKuTFOQxglXkHYigD0PJmIv6teSsDCasViRpuO4NcJ45SeJU0Otoj+atF20Gaafhb" +
            "haGWvJcG39yKEQx8RPvABsCHtdRB4/2VuHuLuEjBTyGfE6dzSOWuAyoa0wnt99Al46XA91RA3YeUe1mHZnv5eNQQh/8hb/LoF+jl" +
            "BGm5oJG4JaJmuH2+bwaqAfigLqf4Aasrvd2XB6SZmjGHCf9+ZGQnElQV9EO6UdqgiOWnNtFcbL7pnUHnAd6MWPmP4zxAYkVxfHek" +
            "lLKbK4N8VEf83aavP/o2ABRoNR+MbsKLcKtTq2GzzUjhO40Sp/T+Ezq5lJqn79HIvgwAJdIpbgO3t0YFYX6LBNJCqkv2yqkmuqZp" +
            "rj33RL8GsAMlimatD+FVSfQ0Jf4ewu3DlxWHPJ5Dnu8zb0/0bAD88DjO3qYvfAiv2vc6bOlw842TCDphvOe9xP0YgEr/KI40IawX" +
            "Cava+xfslZMI5Lua6T0X1D0ZAD8YTelvyq+S30d40mU7etDTKGWvBvBUDKU/4dSGiceQkR657YwW8l+rknc3fZ3pagAolcZYX2j6" +
            "woVwqsM70qO2nXBAH3YhXZfn91IDbEGpgh/5IYzPepvfyUAfNCLU9WCGjgag0h/pa1hpFBBGjfP7aI8zlb3ohvqvM9LNADaFXvoT" +
            "Rl2187J5HWcC9EJ7iDvWAt2aQNvMDRYi6ZNc4RHS1tiOOjyjAdiKz9LWdQ8C1n0c5fflDeERzPJy9GMJujzjytRONYCaP8EeboXy" +
            "q9Tf3/Q5oYCyaZdgaM3mJ82dRicDmPE/BcJhX9UZFhRKWoj2YdMXFFsIW9vCvK0B8I8XY8XB7pIifLcIn5f+gaDmMnnyFPIj+RLc" +
            "UfiEacbmfNsdYURIG15eNG9wkNBvaYWneQuH72lM+VEeH0ZUvStB55NGHYfYnHAg/46iM1vNO8FMBvAfs5pQ0fmQhXd+SQcp+5vI" +
            "o3wv2P6Q0x0MQK2Gu5FJy2SmNYH4h9rxFazyEz4dTVKo8vONcZRfG39Upa9HXPkjhzxUbT3tvop2BvCEPYaKji4pDOKvyRPdaabl" +
            "3674FYJ8nTaw064TvNrcUPnc3NxpUf5SD3dySmM5+Tup3zbJAPjLBWR+sLc5Ej5dpHzOvLmihEE+5ff9Qr+KQt5K+ScVblMNYK09" +
            "horW/RRy4gBxf5vf9pK/4pDPa+yxwdQmkIb5QkZndeaOjfb4nWZpMGk+YKoBBL32B4o6kVnzHt7hTQNdvTqxWG/CAHi5ECUIetsj" +
            "4ct9t5clhia5nARQQUeeT9xd3WoAoY/+iKEuQ2gH8fZJrvR4xNxJTaCJlwGTuwFA6P0eJ38mCvtWAwh97b/OgS9i44sPeyYGeqTL" +
            "PBrHpjQMoF6va2FX6Kc9F3XaQ8hrnpziaGySaRgAyh9DKVjUCJAbQIJQAzR0vmEAmSdFMH5f0pwm9+uPrA9wj7mOkwqNbZuZAXhH" +
            "0EmN35pAENomZscpmmYNQPt/nHawG4CTFOi8ZoQXygBc+Z0kke6P1ev1DVjDCXsXLAR26Gvx28Hv3rHHQuDntYPt36RxEbPYI4f4" +
            "aRnJH5CVxDGq+5YJ+54x/niJ59ebr8KFcEZlAPys7irYjBSygSdEKEyfw9G+iijWVpFHh9QJ9nHwAkhN+QUF1HvE+YB5Y2BcfYDf" +
            "mcfJCdL0VGrK38LfiH8sN/SMqwaI4uK7yPi3ucmB4WvBYiwHFs/L5gGcHEEJKtnh7YNozmyVAfhiMCdV5ssAfDeUkyqzZAAh3ebh" +
            "OGUyWwagM90dJznoq831TrCTNN4HcJJGBuA3LDrJIgO40Xx0nLS4c+fODTcAJ2UaBuA4ySIDuNZ8dJzkuOY1QAHQtvS5lUiQARR1" +
            "4FTK/MlcJ2yu18bGxn41j5Mf66kFotoemCg3tSHG5wFyhkJFJw4cQ/y8pbC5rU3xm8iwY/YiWFCm6DbF89O6z+yfSBCb4gmPLhm8" +
            "jBRyz1oGOvUh33jKvCHzsjbFq6r+vukPF8IZ5akQoUF0VeOfREF3IoX0/yIygMfVCY5m944zPCjmLGQThvAdkvRSeOJ/VZ3gmzyk" +
            "voUvOcj3BeT7a+ZNEtLgSjYPcMVcJy2SvRxQpT8GcNsNIGFQgJSPxWzofGYAP5vrOKnQ6Pt6DeCkyk/6IzMAHwlykoLm3281QK1W" +
            "u0qnIJbj7JycIM9TXgncOL0uqwHEeXOddEjSADD8K9QAjUnACQPgxTf26CRCwnk+cXBxaw1w2lwnESgJdXlHESwwN0gw/DP2OKkG" +
            "uESC+P7gRCCvr9L3u2jevAn9xPG2NYBI9Uz7FHnZ3CIIdkcchn+Jwn6ioJ9qAN4PSACU4CKl/0nz5gq/rcV2IW8JnVTITzIAAu79" +
            "gIqDguruso3mLYLQj9ufaP+LqQZwRQlk3iQgvsnsiSau2hCzESly+DNYAyD+t4n7pOH+qU0gcdbcVLhgbqWxkn/dVAXIG76z0h5D" +
            "5ALxnzTh284APjE3CUiQf9ljZUEpLxLPZUUrv7HG3BCZptvTDIBEOk2CJdMsIL6HiW8hHcJRQ7y0xGUjHd6HiGfhs771en0+31lu" +
            "3qAgHdT8OW7eCdoZgPaMHm360gAF2UgC7UQ0FxLtKRmE/RqiUY5XcR8iXvcVNdozA2vNDRFdXTutYB8zdxIkXnAb5ZWxZGbum+Kd" +
            "/KAG+AolW23e0HicsH1mzxO06wOoFlBJeNm8jtMV9GUOTqjNH5X8bYf42xqAccRcx+mF3RSc4/YcGscJW9uzkDoZwHEsx0+Nc7qC" +
            "nsxDdpk3RD42dxozGgDtbR2VktqcgDMAKP8+Slg1gYKDsF1Bl2ec6+lUAwhvBjkdoeOrkyV2NH3hgWF21OGOBsB/PokF+X5hpxOv" +
            "oSdB3jSK7mrV56Gmrz3dDECTBwfM6ziToPRfi35sMm9wELaDSMc9Lt2aQOIolpTUAjmnO+iEjn4/0fSFB+HTqM97Td/MdDUA1QI4" +
            "bzR9jtNQrjnIF+hGyIfrHiJ8XZf09FIDyAgOeS3gCPRAl3+cQCeCPVaR8N0ifD0V2r0agH7wA/M6CYNyvYsuhLrcIUMTXz0V2D0Z" +
            "gPEOkfdN84mikp9O7/soVrBDnoJwqsne88BNzwZAxG8gB83rJARKpTb/l6Erv3G0Vqv1PHTfTw0gVAt4XyAhyO+FyHcof+jNHoVV" +
            "TfVXzdsTfRmAagGcPU2fU3U0zm/KH8s9AgcIa18bf/qtAbRGSPMCvkaowmh5A3IMZVKzJ4p7xNBJnff5d/P2TNsNMd3gY6oWf+CD" +
            "pU2B873rGN/d5nUKgDTWqs59PO4oM29z4s+Eue+Cue8aQPAhXajxVtNXDnxzLqXSIvM6OYLSq5P7CvIj6fxcbMpPuDXsOVCrZKAa" +
            "QPDR2ZZgpZ0Dw/d0rMUKxPcpDAmFifJNe3ifQJaTpqFuZukIOqFjTh6w5ft9M7ABCD6+HufTpq8c+OY5MutpJOXLHfqCNFOJLoWf" +
            "z7PO7VlD+gW5fbFfiM/zKP875u2boQxAUJJoTUip120SadUA2rMs8dqgPTqiXKc0zyV/Qj6rc2DQAx10qyNfBtaBoQ2AQKjj9D2B" +
            "CP1IbKdCoHNq+iyj9B/q8IaBOsGtoPg6cm+rlcqOUwro3M5hlV8MbQCCwJxFfOOMUwoUtofRt8PmHYqhm0AZBErLZNUfCPl0MCdy" +
            "0DG1+zUSmMutprkZgCBwcxH1B0I/I96JEHRLSv8gTZ/c9qnn0gTKQPGvI5sJqPcHnCJ4Jk/lF7kagMAAziP7zes4uUChegjln3a6" +
            "87Dk2gRqpV6va9vcBvM6zsCg/CpUtdan7fGGw1CYARBodYq1mjD4deROuKBDl9EhXe6RS6d3KoUZgCDwWi+kI7OX2ivH6Rl05yq6" +
            "oxGfwjZhFWoAgkhopvhrIqFzZBynJ9AZTbCuQrTyuDAKNwBBZBYg3xIZXy7hdAVdUXNnFZ3eom6yn6AUAxBEKttbGsUOI2c0oCM6" +
            "jlMd3kkXWhdF7sOgM6GqDFlHBHPvyTvVQMqPs7ks5RelGYAgYo3hLCJaSI/eiZdM+Wn2lHpjZ2lNoFZsa6NGh7xP4DTa/OjCY2WW" +
            "/Bml1gAZWLmWsa4g4oX28J3wQQc0xKnRntKVX4ykBsgg8hoi1QrSJfbKSQjyXuP8KvlHVhCO1AAEiaDJMhmB9qo6iUCea4ZXoz0j" +
            "PWlwJE2gVkgAtf/UMS618+OMDvJagyFa3jDyYzZHbgCChNDY72YedcW/L6WuMOSvLq5QyR/ESODIm0BTIYFWIx+RQD5CVCHIUym8" +
            "1vPnvqR5GIIzAEFiqXMsI/CVpBWAvLyEsxHlD+7G0SCaQFNB8bUQSrPGfR926oQFeagN7CtCVH4RZA3QSr1e1yZ71QaVPNypqqD4" +
            "GtzYieRyekNRBG8Aws6xlBH4UGkEWJNnq014Bk2QTaCpkJC/IKtIWB3A1fXqS2c0qNRHnqegeigG5RdR1ACtkMA6yvt1HreT0LGd" +
            "YV9ZyBON7uxRYdV8EwfRGUAGzSItn9CVnb7dcoSg+FrmrrZ+lLcGRdEEagclzUVkGRnwLOLXt5YMaX4L2Y/i/zFW5RfR1gCtkBE6" +
            "kS672ifKix5igXTWTP1R0vlVJPo7GiphABlkjibQ9vKo/oFvvcwR0lU7+dTOP0DNG+SY/iBUygAyyKw5OLtxd2EIenYGxBRf63fe" +
            "QCp3R3QlDSCDzNNS6+087iXzfG1RH5BuN0izgzy+h1vZoedKG0AGmTluhrCNzPTNNx0gnTSqc4RHlfqVH1xIwgBasf3ITyJbyGA/" +
            "xh1QepXwat9/TPv+QuNlIiRnABlkuibRVuJuw92AMSQ1ekS8NZpzykr707hJHleTrAG0gjJoxGgDrmqGaO/M7YYpvUr4T4ijLpdO" +
            "flmJG8AUUBIp/1LcNbhafLcERYl2yQXx0MI0nbhwhnhoK6KfydSCG0AXUCCNJOlS6UeQ1SjQ4sZfBAph1QkLukz8jLk+S94BN4A+" +
            "QcE0r7AIV6dd34/ci+j5XpSttJqC72sySsou9ye+LVcXyPlq2T5wA8gRGQWSGcQ9iJpTkmwOQqNOMpLZKOqkDT78P5XUWWmdLTGQ" +
            "MqvJokMDfsa9IsXnWUOVfnjA0Nx11/8BvkBQQHZaZFAAAAAASUVORK5CYII=";
        private const string BilibiliPng =
            "iVBORw0KGgoAAAANSUhEUgAAAMAAAADACAYAAABS3GwHAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMA" +
            "AA7DAcdvqGQAAA99SURBVHhe7Z1viBXXGYdzL37YD0ItWLolW7IFA37YgKGWGmrA0EANMcTQ9EMhBQMRUjBgoFAFQyybYr75IQUD" +
            "KShEsMUUE0yIIQUFhaRoMKWCFoVYuiEWAxEUFJS7fd47rxt1792dufecuTNzfg+8e+bMzj3/5vfOnDN/ztwnhBBCCCGEEEIIIYQQ" +
            "QgghhBCiYbQ8rBWzs7PLCFZjS1k+1W63Z7r/EKVBu49hU61Wa4roRZZn2A8Xsv+K4NDAqzqdzkHsC5bvgnWXscPYBt9cRICmXkYb" +
            "78ZOYzez1v8WX/+iby5CQLuO0ajTvRq8F2z3NsFy/7kIBO36LHY5a+WFYbujBJP+UzEoNORq7GzWrPmxHYXpbBAAmnOctjyctWx+" +
            "+M1V7AVPRhSFNrTT7X+z5iwOv72JPevJiQGgGU38hQ9Ad8Lvt3hyogg03F5vw4FxJ9jqSYoC0HxDi9+wfUCw1pMVeaDRNmTNFwY5" +
            "QTFosskQ4r8NaZ0mWOLJi8WgwY5nTRcOOUE+aKqVtNVXWauFgzQ1JssLjXXV2y0opLvbsxA9oImiiN8g3bc8m0rR9rAy0FArWq3W" +
            "Uo8GhXS3ygl6Q7tModOjtNG4rwqN3TCrHJVzAFjlYRTkBPNB+DZI/SSi+I2YaQ9MFR3AHnOIijvBQXZ88gMzEz/2IW0S5ax7Bzc8" +
            "rBRVdIBLHkaFHf4sO/5Ayk5QoviNMx5Wiso5ADujtIa6wwnGfFUycAa0ulufvwzxG//wsFJU0QHsycJzHo2OO8HHWFlCGDkmfoID" +
            "1L3Ms19p+7T2IMZNWKkgCrv30HgnMPFjuR4sDAX56UZYUWi0wg9gDYs7QWOfJKV+NvgvW/yWX9Qre42EhpvAvsmasTzI0x4BqOQl" +
            "u2GgXluzGpbOTi+CKAqNt9GPIKXSNCcYlfjJV5eah4UGNCeI8mjEQrgT1P6lDuqxK6tRuUj8AaEh147ICey5mJVejNpB+XdnNSkX" +
            "iT8CNKicoAAjFP8bBBJ/DGjcKRdkqViemM1CUXko7hLKOvTLRINAvnrGKja0c7RHdheCPO3sU+k3myifid+6H6Uj8ZcI7W1OMG96" +
            "lNhU2Qko18jED9u8GKIsaPQg76wWpYpOQHlM/Ie6BSwZ8tWbdqOC9h+lE1RmYEx5dmQlK5cmiL+SUyPStsuxyVarNUE4waoHMAt7" +
            "3Zxaznalv21Eub4mqMojvmtLfrDN6n+N4FQWm4e1jU1X+R8PZyjfRayUR92LMHIH4CiyhuBJzLoVJvIJGiq5x5NTAKe5RWAOcRE7" +
            "xX7+gPAEoa0fCaU7AI1gk6quY/GX2Hoqb6IXieJn0iPYe2jhCGZnltIoxQFc9PYM+tOYiT6ZZ+9FftCIvTZ5DPsbGnkHu9L9R0Si" +
            "OgAVsn7pc4SvUhlNlipyg2bszPBHdPMmFu194mgOQN/eJkKapvB6FlwMDI5wAQ2ZI+zzVUEJ7gA+qN1Fga2fL0QQcITPCba3220b" +
            "LwQjmAMgfBvMvoHwN2ZrhAgPjmBjhJdwhCCXoIM4gB/1DyH+xr1JJaoHTmBXin6NE7yfrRmcoWeFoDCbCGJOqSfEXaA1u4p4iAPv" +
            "jmzN4Ax8BkD4SzAb5OpBKDEy0OB+NLgZG+hK0UAOQKb2dcaDZLreVwkxMtCi3VV+Civ8qEVhB+C0s4LgMJnV9lVB0TxwAhP/U4wL" +
            "+j2f1JNCDkAm45jNIqybWqJyoM0raPMRLPcsdLkHwSRufX7r9kj8opKgzWVo1N6LyD3DeBEHeIsMKv1KoBBodKUdqLFcj4fncgAS" +
            "20bCdrlTiMqDVh9Hs294dEEWHQMw6LVneuwml6a6ELUCJ/gtg+I3PdqTBR0A8dubVjbo1ePLonbgALfQ7hPY333VPPo6gPWhsLP8" +
            "2C57ClFL0LBdGfoR1vPdgr5jAH74osQv6g4atitDr3p0Hj3PAPzA7vSe58elP99DvnZL+wT2HnaJMtgNjtsvVo/s3VFRDPbjJDZu" +
            "GiK0J4V/jj1OvPTutGvqIcYDF7I1i8APdmKlwVjjJnYAs88VabzRUNi3Y+zj9dhb2PXuzi8J8tvrxVgYtl3OxqV9mIK8PiTQW2OJ" +
            "wX5fgb2dqaA0FtcZhSplVmHysQmt9NZY4qCBVWjhZFcUkSGfjz3b3rDNJBtFPzWRhx31o38QW9QDtGBdo7JmtH7cs50PhdjjG0WD" +
            "PKYJdFNNzANtbMGifhKL9I97dvPhn1GnHbcKelZC9ASNlPEZ1/lXN1lpn82PBpXa41kJsSDIZVummjigxRc8q29vhLH+F74YHNK2" +
            "Ke9e8qgQC4JWXkczf/ZoDGwu2i5zN8LwCnvsIfhbXlTEbmY9iJU656OoN+jGHsU5iW6CXyIn3Wuk+z3sRvcMgPhXEInyiiPpbsck" +
            "flEINGMPsr3s0aCQrj3p0L0a1HUAVtjEtcEhE5u8aH8WE6IY6PIYGgo6E9wd2ETNmQOQyVyfKDB29NfzO2Jg0M92XwxNd0aTFuK3" +
            "a/I3LRIS0p1pt9s/9KgQA0MX/TiOEPx1XDT6oJ0BYn2gItapS6THRx4GBaeaMAeINcuDPc4sRAje9TA0k21OA8HPAKR5A+/q+xqa" +
            "EEWgK30GTdl3xYJi2m/bacDjITlHutG+6iGSxL4PEJr77QzwfY+ExN7gEiIkMTQ1HmsQHPx0JZLHvjkcmu4gOLgD0P350heFCEWM" +
            "M0AcB4DKfRFc1BsOqsE1RZrjsQbBQtQCOwMIkSxyAJE0cgCRNHIAkTRyAJE0cgCRNHIAkTRyAJE0STlAp9OZwHbYG0bY5VkgvI6d" +
            "xGzG4q1YY7+JQN2s/jb72h7M6nwVS6b+PTERRKBSH9SjPEvZsbuxRec9tW2w37HYqOkbqc8m6rXorN9VrT/lWdctYGAa7wCUZZwd" +
            "ejorVn74zSdY7Y+GVMXqfzirVX6qVn+KFMUBGt0Fon7LsaOtASZX4jdrCD7m97X9YAdlt8ml7Auf9qXPQjSh/nlougPYl+0HnvCL" +
            "39pnfnZ5tHZQ9q0u5IGoe/3z0FgHYMdtZAcO/QEO0thCWrX7kAdlNsefzmKDU9f656XJDtD3y4BFIa1cXx2vEpR5N+Id8+hQ1LH+" +
            "eWmkA9jgjZ0fbFJV0ppCBHX7os3AXZ97qWn9c9HUM8BGD4OBAILPTBYLDgBTiDaoYOtU/yI01QG+42FIfuphHQh29L+DOtU/N011" +
            "gBivea72sA782MOQ1Kn+uWnsIDgCQQaUJRGjrHWqf27kACJp5AAiaeQAImnkACJp5AAiaeQAImnkACJp5AAiaRrpAK1WK8Zc8rX5" +
            "5kHq9S9CIx1gdnb2lC+G5DMPK0/q9S9CU88AJ3wxGDHSjEXq9S9CUx3gCkfBcx4dGtK6RnAmi1Wf1OtfhMYOghHBX30xBO+Q3i1f" +
            "rgWp1z8vjXUAeI0j19Cf1iSNGXb+yx6tE6nXPxdNPgPcwp5nBw77veLNpHPFl2tD6vXPS5PPACYCOwK+jAgGOn3zu9fa7fYRj9aO" +
            "1OufCyoZg0pNjdjpdNZg571si8K2X2GFJ5OqKk2oP8XSzHCDwlHsU46GD1PfP2F9uwT87xb2F7Z9iN+876trT+r1X4gWFZ715ZA8" +
            "TyPu8+XKwdFtisAmjrJ3Z20S2H9SXrvMd4awkVc77qSO9UemNjnX0SwWjiQdQNSPWA6QRBdIiH7IAUTSyAFE0sgBRNLIAUTSyAFE" +
            "0sgBRNLIAUTSyAFE0sgBRNLIAUTSyAFE0sgBRNLIAUTSyAFE0sgBRNLIAUTStGcHnDFAiCZgZ4CZbFGI9DAHiDHt9aSHQoQiuKbo" +
            "/VyMcgYg4ft9UYggoKkYX/+fidUFilFYkTYxDqpdB/hfthwUOYAITQxNXYp1BljJKWu5LwsxFGjJJu9ak8WC8mUUB2i1Wkso9HqP" +
            "CjEsa9BUjANqtDGA8aSHQgwFB9MoWsKpZlq20Ol0rhMZ664NBIW+RprfxXSjTQwF+jyPjlZ4NCQ/sDOAEXwOeAq8FCfY4lEhBgIN" +
            "bYwhftK1iYC7g2DjAw9D83syWubLQhQC7dhYctqjoXnX/nQdAE/oRkJDuuMEW7OYEIV5Dg3ZVO7BId2PfDGDftZxvC04pPsNFqP/" +
            "JhoM0lmObr7IVBQW0r3s2Xz7ODQeEaUbRLrWBTpMvkuzNUIsDFqxrs9BtBPrmbK5r9/MOQAZvuOLwaEidmPsoFXMVwnRF3SyB83Y" +
            "BzFi0ftgz6kh94fUBoH09xDICURf0MiOTC1xIP3rBL17I/xjZ3eriFCADwnUHRJ3gSbG0MberkgiQh6HPMv58P9lbPBNtmk8yOMs" +
            "gX2kTQjT3Tia+KQrjvis8mx7wwbbsu3iQoWvYltZDHoHWtQH9r0Ndjehg69ME7Ehn72edX/Yzk5FpRTIIK/z2HOevUgE9vl67LTL" +
            "IDrkdR3LdzmeDV/035UGef4Lm8ZiPPYqKgD7dgrbgZXV3ZmDPHd7Me6i+zDcvbC9nZrOtuI8gLQo5H2J4Bj5/9uWCS1+pftPUQvY" +
            "b3ahY5x9N8HyAyyvY3kk74qT/xXyfhD72lfN0dMBDDzGbkO/7VEh6swf0PJOX76Lvg5g4AQn+eFqjwpROzj6z/jR/4avuou5O8F9" +
            "eMa6IL4sRK1Au/ZOylP9xG8s6ADtdtveFjMn6JuAEFUF4f8G+9yjPVnsDGBO8CnB5iwmRD3goP0K4l/0Mf9FHcDACfaT4GseFaLS" +
            "oNX9aDaXXhccBN8Lg+JDeNVGjwpRORD/p2j0MSxXt72QA5C4ved7nMQXfp5CiBGANu2Kz0+w3BducnWBbkPCNqp+goxO+CohKgGa" +
            "tJfcHy0ifqOQAxiWAfYYGe7zVUKMFLT4Ppp8BCs803lhBzDI6BaDjOdZ3E7mmvdHjAz09zp6fAa75qsKUWgM0AsGxhsIDlAAveQi" +
            "SsMOvGhuMzZUT2RoBzBwApu64jCF0YcxRHQQv3XDf4UNPRYdqAt0L3SHbADyCAXbpy6RiAn6ete0FkL8RhAHMCjQJR8XPGyFzNYK" +
            "EQY0dYzgUTRm/f1gn/UK0gXqBQVeh01T2LW+SojCoCHrXeR6rGEQojnAbajARmwXFdBL8CI3aMZuar3C4n7CaN3q6A5gUJnbH8x4" +
            "GltPhfQJJTEPNGJvbNlM5R/YER+L/hRyKQ5wL51OZzWV20CFnyTUCzcJgwbOEZjYbbY2e46n1IsoI3GAO8EZ7GxgZ4efYTabtMUn" +
            "aAhNq94gELrdqLL3S27bZ9gRBrUXCEfGyB2gHzTYGGaOYA4x6cuaVrE+2JWaOcGz7wa6UyuEEEIIIYQQQgghhBBCCCGEEEIU4b77" +
            "/g8irOi7ATgN/QAAAABJRU5ErkJggg==";
        private static Bitmap Load(ref Bitmap slot, string base64)
        {
            lock (Sync)
            {
                if (slot != null) return slot;
                byte[] data = Convert.FromBase64String(base64);
                using (MemoryStream ms = new MemoryStream(data))
                using (Bitmap temp = new Bitmap(ms))
                {
                    slot = new Bitmap(temp);
                }
                return slot;
            }
        }

        /// <summary>Paints the brand tile (background + official mark) inside bounds.</summary>
        public static void Draw(Graphics g, BrandMark mark, RectangleF bounds)
        {
            Color tile = mark == BrandMark.GitHub ? Color.FromArgb(0x24, 0x29, 0x2F)
                : mark == BrandMark.Gitee ? Color.FromArgb(0xC7, 0x1D, 0x23)
                : Color.FromArgb(0xFB, 0x72, 0x99);
            Theme.FillRound(g, bounds, bounds.Width * 0.25f, tile);
            Bitmap logo = mark == BrandMark.GitHub ? Load(ref _github, GitHubPng)
                : mark == BrandMark.Gitee ? Load(ref _gitee, GiteePng)
                : Load(ref _bilibili, BilibiliPng);
            float inner = bounds.Width * (mark == BrandMark.Gitee ? 0.76f : 0.72f);
            RectangleF logoRect = new RectangleF(bounds.X + (bounds.Width - inner) / 2f,
                bounds.Y + (bounds.Height - inner) / 2f, inner, inner);
            InterpolationMode oldMode = g.InterpolationMode;
            PixelOffsetMode oldOffset = g.PixelOffsetMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(logo, logoRect);
            g.InterpolationMode = oldMode;
            g.PixelOffsetMode = oldOffset;
        }
    }
}
