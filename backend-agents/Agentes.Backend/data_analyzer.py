import pandas as pd

def analyze_sales_data() -> str:
    # Create a simple data structure
    data = {
        "product": ["Agent A", "Agent B", "Agent C"],
        "sales": [150, 200, 50]
    }
    
    # Load data into a Pandas DataFrame
    df = pd.DataFrame(data)
    
    # Calculate the total sales
    total_sales = df['sales'].sum()
    
    # Return a success message with the result
    return f"Data processed natively with Pandas! Total sales: {total_sales}"