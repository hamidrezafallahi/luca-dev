namespace Domain.Enums
{


    namespace Domain.Enums
    {
        public enum PaymentStatus
        {
            Pending = 1,   // در انتظار پرداخت
            Success = 2,   // پرداخت موفق
            Failed = 3,    // پرداخت ناموفق
            Cancelled = 4, // پرداخت لغو شده
            Unknown = 5    // outcome not established; requires reconciliation
        }
    }


    //public enum ShippingMethod
    //{
    //    Post = 1,
    //    Courier = 2,
    //    Freight = 3
    //}
}
