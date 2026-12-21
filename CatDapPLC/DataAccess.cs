using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Data.SqlClient;
using System.Data;
using System.Web;
using System.Net.NetworkInformation;

namespace CatDapPLC
{
   public class DataAccess
    {                
        
        public static String ConnectionString = "SERVER=192.168.207.6\\SQLEXPRESS; Uid=sa;Pwd=Jtechn@1234;Database=SmartManagement";
        //public static String ConnectionString3 = "SERVER=192.168.207.3\\CAPUTTINO; Uid=do;Pwd=Abc123456;Database=STOCKMANAGEMENT";
        //public SqlConnection con = new SqlConnection(ConnectionString);
        //public SqlConnection con3 = new SqlConnection(ConnectionString3);
        public DataTable RunQuery(string str, params SqlParameter[] parameters)
        {
            DataTable dt = new DataTable();
            using ( SqlConnection connection =  new SqlConnection(ConnectionString))
            {
                //OpenConnect();
                connection.Open();
                SqlCommand cmd = new SqlCommand(str, connection);
                if (parameters != null && parameters.Length > 0)
                {
                    cmd.Parameters.AddRange(parameters);
                }
                SqlDataAdapter da = new SqlDataAdapter(cmd);
                cmd.CommandTimeout = 1800;
                //da.Dispose();
                //da = new SqlDataAdapter(cmd);
                //dt.Dispose();
                da.Fill(dt);
                connection.Close();
                //CloseConnect();
            }
            return dt;
        }

        //public void OpenConnect()
        //{
        //    if (con.State == ConnectionState.Closed)
        //    {
        //        con.Open();
        //    }
        //}

        //public void CloseConnect()
        //{
        //    if (con.State != ConnectionState.Closed)
        //    {
        //        con.Close();
        //        SqlConnection.ClearPool(con);
        //    }
        //}

        //public DataTable RunQuery3(string str)
        //{
        //    OpenConnect3();
        //    SqlCommand cmd = new SqlCommand(str, con3);
        //    SqlDataAdapter da = new SqlDataAdapter();
        //    DataTable dt = new DataTable();
        //    cmd.CommandTimeout = 1800;
        //    da.Dispose();
        //    da = new SqlDataAdapter(cmd);
        //    //dt.Dispose();
        //    da.Fill(dt);
        //    CloseConnect3();
        //    return dt;
        //}

        //public void OpenConnect3()
        //{
        //    if (con3.State == ConnectionState.Closed)
        //    {
        //        con3.Open();
        //    }
        //}

        //public void CloseConnect3()
        //{
        //    if (con3.State != ConnectionState.Closed)
        //    {
        //        con3.Close();
        //        SqlConnection.ClearPool(con3);
        //    }
        //}

        //public void ExcuteQuery(string str)
        //{
        //    OpenConnect();
        //    SqlCommand cmd = new SqlCommand(str, con);
        //    CloseConnect();
        //}        

        //public int ExecuteNonQuery(String sql, params Object[] parameters)
        //{
        //    OpenConnect();            
        //    SqlCommand command = new SqlCommand(sql);
        //    command.Connection.Open();
        //    for (int i = 0; i < parameters.Length; i = i + 2)
        //    {
        //        command.Parameters.AddWithValue(parameters[i].ToString(), parameters[i + 1]);
        //    }
        //    int rows = command.ExecuteNonQuery();
        //    CloseConnect();
        //    return rows;
        //}

        //public object ExecuteScalar(string sql)
        //{
        //    SqlCommand command = new SqlCommand(sql);
        //    command.Connection.Open();
        //    object value = command.ExecuteScalar();
        //    return value;
        //}

        //public DataTable GetDataTabale(String sql)
        //{
        //    OpenConnect();
        //    SqlCommand command = new SqlCommand();
        //    command.CommandText = sql;
        //    command.Connection = con;
        //    SqlDataAdapter da = new SqlDataAdapter();
        //    da.SelectCommand = command;
        //    DataTable dt = new DataTable();
        //    da.Fill(dt);
        //    CloseConnect();
        //    return dt;
        //}

        //public void sqlBulkCopy(DataTable dataTable, string destination)
        //{
        //    SqlBulkCopy sqlBulkCopy = new SqlBulkCopy(con);
        //    sqlBulkCopy.DestinationTableName = "[DatabaseRepairPart].[dbo].[Status]";
        //    OpenConnect();
        //    sqlBulkCopy.WriteToServer(dataTable);
        //}

    }
}
